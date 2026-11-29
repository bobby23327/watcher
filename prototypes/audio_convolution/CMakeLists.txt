cmake_minimum_required(VERSION 3.20)
project(watcher_audio_convolution LANGUAGES CXX)

enable_testing()

add_executable(convolution_bench convolution_bench.cpp)
target_compile_features(convolution_bench PRIVATE cxx_std_17)
add_test(NAME convolution_bench COMMAND convolution_bench)

set(WATCHER_GODOT_CPP "" CACHE PATH "Path to the pinned upstream godot-cpp source")
if(WATCHER_GODOT_CPP)
    if(NOT EXISTS "${GODOTCPP_CUSTOM_API_FILE}")
        message(FATAL_ERROR "Dump the installed Godot extension API with run.ps1 before building the extension.")
    endif()
    set(GODOTCPP_TARGET "template_release" CACHE STRING "Godot target type")
    set(GODOTCPP_BUILD_PROFILE "${CMAKE_CURRENT_SOURCE_DIR}/build_profile.json" CACHE FILEPATH "Exposed Godot classes")
    add_subdirectory("${WATCHER_GODOT_CPP}" godot-cpp EXCLUDE_FROM_ALL)

    add_library(watcher_audio_dsp SHARED effect.cpp)
    target_compile_features(watcher_audio_dsp PRIVATE cxx_std_17)
    target_link_libraries(watcher_audio_dsp PRIVATE godot-cpp)
endif()
