cmake_minimum_required(VERSION 3.16)
project(CrossPlatformModNative LANGUAGES C)

add_library(crossplatformmod_native SHARED crossplatformmod.c)
if(WIN32)
    set_target_properties(crossplatformmod_native PROPERTIES PREFIX "")
elseif(ANDROID)
    target_link_options(crossplatformmod_native PRIVATE "-Wl,-z,max-page-size=16384")
endif()

install(TARGETS crossplatformmod_native RUNTIME DESTINATION . LIBRARY DESTINATION .)
