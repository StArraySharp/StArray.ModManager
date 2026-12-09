cmake_minimum_required(VERSION 3.22)
project(modmanager_android_dependencies LANGUAGES C CXX)
if(NOT ANDROID)
    message(FATAL_ERROR "Configure with the Android NDK toolchain.")
endif()
include(FetchContent)
set(DOBBY_DEBUG OFF CACHE BOOL "" FORCE)
set(DOBBY_BUILD_EXAMPLE OFF CACHE BOOL "" FORCE)
set(DOBBY_BUILD_TEST OFF CACHE BOOL "" FORCE)
set(Plugin.SymbolResolver OFF CACHE BOOL "" FORCE)
FetchContent_Declare(dobby
    GIT_REPOSITORY https://github.com/jmpews/Dobby.git
    GIT_TAG 9c85e74f92eda36b99ddb0fddb17a9df2278a4d3)
FetchContent_MakeAvailable(dobby)
# Required by modern Android devices with 16 KiB pages, including NDK r27 builds.
target_link_options(dobby PRIVATE "-Wl,-z,max-page-size=16384" "-Wl,-z,common-page-size=16384")
install(TARGETS dobby LIBRARY DESTINATION "${ANDROID_ABI}")
