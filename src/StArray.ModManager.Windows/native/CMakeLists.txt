cmake_minimum_required(VERSION 3.20)
project(StArrayModManagerWindowsHooks LANGUAGES C)

if(NOT WIN32)
    message(FATAL_ERROR "The MinHook bridge must be built for Windows.")
endif()

# Native code only relocates machine instructions. Graphics detection, callbacks, COM
# ownership, resize handling and frontend orchestration are implemented in C#.
add_library(minhook SHARED
    minhook/src/buffer.c
    minhook/src/hook.c
    minhook/src/trampoline.c
    minhook/src/hde/hde32.c
    minhook/src/hde/hde64.c
    minhook.def)
target_include_directories(minhook PRIVATE minhook/include)
target_compile_definitions(minhook PRIVATE _CRT_SECURE_NO_WARNINGS)
set_target_properties(minhook PROPERTIES PREFIX "")
if(MSVC)
    set_property(TARGET minhook PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

install(TARGETS minhook RUNTIME DESTINATION .)
install(FILES minhook/LICENSE.txt DESTINATION licenses RENAME MinHook.txt)
