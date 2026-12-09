cmake_minimum_required(VERSION 3.22)
project(modmanager_linux_dependencies LANGUAGES C CXX)
include(FetchContent)
set(DOBBY_DEBUG OFF CACHE BOOL "" FORCE)
set(DOBBY_BUILD_EXAMPLE OFF CACHE BOOL "" FORCE)
set(DOBBY_BUILD_TEST OFF CACHE BOOL "" FORCE)
set(Plugin.SymbolResolver OFF CACHE BOOL "" FORCE)
FetchContent_Declare(dobby
    GIT_REPOSITORY https://github.com/jmpews/Dobby.git
    GIT_TAG 9c85e74f92eda36b99ddb0fddb17a9df2278a4d3)
FetchContent_MakeAvailable(dobby)
