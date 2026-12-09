#include <atomic>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <dlfcn.h>
#include <pthread.h>
#include <string>

// Minimal .NET hostfxr declarations. The ABI follows hostfxr.h; keeping the
// bootstrap dynamically bound avoids baking a machine-specific SDK path in.
using hostfxr_handle = void*;
using hostfxr_char_t = char;
struct hostfxr_initialize_parameters {
    std::size_t size;
    const hostfxr_char_t* host_path;
    const hostfxr_char_t* dotnet_root;
};
using hostfxr_initialize_fn = int (*)(const hostfxr_char_t*, const hostfxr_initialize_parameters*, hostfxr_handle*);
using hostfxr_get_delegate_fn = int (*)(hostfxr_handle, int, void**);
using hostfxr_close_fn = int (*)(hostfxr_handle);
using load_assembly_fn = int (*)(const hostfxr_char_t*, const hostfxr_char_t*, const hostfxr_char_t*,
                                 const hostfxr_char_t*, void*, void**);
using managed_fn = int (*)();

constexpr int load_assembly_and_get_function_pointer = 5;
const auto unmanaged_callers_only = reinterpret_cast<const hostfxr_char_t*>(-1);
std::atomic<managed_fn> g_stop{nullptr};

void report(const char* message) {
    std::fprintf(stderr, "[StArray.ModManager preload] %s\n", message);
}

void* initialize_managed(void*) {
    const char* root = std::getenv("MODMANAGER_PRELOAD_DIR");
    const char* hostfxr_path = std::getenv("MODMANAGER_HOSTFXR");
    if (!root || !*root || !hostfxr_path || !*hostfxr_path) {
        report("Set MODMANAGER_PRELOAD_DIR and MODMANAGER_HOSTFXR before launching the target.");
        return nullptr;
    }

    const std::string root_path(root);
    const std::string runtime_config = root_path + "/managed/StArray.ModManager.LinuxPreloadAgent.runtimeconfig.json";
    const std::string assembly = root_path + "/managed/StArray.ModManager.LinuxPreloadAgent.dll";
    void* library = dlopen(hostfxr_path, RTLD_NOW | RTLD_LOCAL);
    if (!library) { report(dlerror()); return nullptr; }

    auto initialize = reinterpret_cast<hostfxr_initialize_fn>(dlsym(library, "hostfxr_initialize_for_runtime_config"));
    auto get_delegate = reinterpret_cast<hostfxr_get_delegate_fn>(dlsym(library, "hostfxr_get_runtime_delegate"));
    auto close_context = reinterpret_cast<hostfxr_close_fn>(dlsym(library, "hostfxr_close"));
    if (!initialize || !get_delegate || !close_context) {
        report("The configured hostfxr is missing a required hosting export.");
        return nullptr;
    }

    hostfxr_handle context = nullptr;
    hostfxr_initialize_parameters parameters{sizeof(parameters), nullptr, nullptr};
    int result = initialize(runtime_config.c_str(), &parameters, &context);
    if (result < 0 || !context) { report("hostfxr_initialize_for_runtime_config failed."); return nullptr; }

    void* load_raw = nullptr;
    result = get_delegate(context, load_assembly_and_get_function_pointer, &load_raw);
    close_context(context);
    if (result < 0 || !load_raw) { report("hostfxr_get_runtime_delegate failed."); return nullptr; }

    auto load = reinterpret_cast<load_assembly_fn>(load_raw);
    constexpr const char* type_name = "StArray.ModManager.Samples.LinuxPreload.PreloadEntry, StArray.ModManager.LinuxPreloadAgent";
    void* start_raw = nullptr;
    void* stop_raw = nullptr;
    result = load(assembly.c_str(), type_name, "Start", unmanaged_callers_only, nullptr, &start_raw);
    if (result < 0 || !start_raw) { report("Could not resolve managed PreloadEntry.Start."); return nullptr; }
    result = load(assembly.c_str(), type_name, "Stop", unmanaged_callers_only, nullptr, &stop_raw);
    if (result < 0 || !stop_raw) { report("Could not resolve managed PreloadEntry.Stop."); return nullptr; }

    auto start = reinterpret_cast<managed_fn>(start_raw);
    g_stop.store(reinterpret_cast<managed_fn>(stop_raw), std::memory_order_release);
    if (start() != 0) report("Managed Host startup failed; inspect preload.log.");
    else report("Managed Host started in headless mode.");
    return nullptr;
}

extern "C" __attribute__((visibility("default"))) int starray_modmanager_stop() {
    auto stop = g_stop.load(std::memory_order_acquire);
    if (!stop) return 3; // no managed entry was initialized
    return stop();
}

__attribute__((constructor)) static void queue_startup() {
    // Do not initialize CoreCLR while the dynamic loader is executing constructors.
    pthread_t worker{};
    if (pthread_create(&worker, nullptr, initialize_managed, nullptr) != 0) {
        report("Could not create the managed bootstrap worker.");
        return;
    }
    pthread_detach(worker);
}
