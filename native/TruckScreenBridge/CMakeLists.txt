cmake_minimum_required(VERSION 3.24)
project(CurPlayTruckScreenBridge LANGUAGES C CXX)

add_library(CurPlayFrameReader STATIC FrameReader.cpp FrameReader.h FrameProtocol.h)
target_compile_features(CurPlayFrameReader PUBLIC cxx_std_17)
target_compile_definitions(CurPlayFrameReader PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
target_include_directories(CurPlayFrameReader PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})

add_executable(CurPlayFrameReaderTests FrameReaderTests.cpp)
target_compile_features(CurPlayFrameReaderTests PRIVATE cxx_std_17)
target_compile_definitions(CurPlayFrameReaderTests PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
target_include_directories(CurPlayFrameReaderTests PRIVATE ${CMAKE_CURRENT_SOURCE_DIR})
target_link_libraries(CurPlayFrameReaderTests PRIVATE CurPlayFrameReader)
enable_testing()
add_test(NAME CurPlayFrameReaderProtocol COMMAND CurPlayFrameReaderTests)

option(CURPLAY_BUILD_RUNTIME_PROBE "Build the ETS2 SCS telemetry runtime graphics inventory plugin" OFF)
set(SCS_SDK_INCLUDE_DIR "" CACHE PATH "Path to the SCS SDK include directory")
if(CURPLAY_BUILD_RUNTIME_PROBE)
    if(NOT EXISTS "${SCS_SDK_INCLUDE_DIR}/scssdk_telemetry.h")
        message(FATAL_ERROR "SCS_SDK_INCLUDE_DIR must point to the SCS SDK include directory.")
    endif()

    include(FetchContent)
    FetchContent_Declare(
        MinHook
        GIT_REPOSITORY https://github.com/TsudaKageyu/MinHook.git
        GIT_TAG v1.3.4
        GIT_SHALLOW TRUE
    )
    FetchContent_MakeAvailable(MinHook)

    add_library(CurPlayScreenBridge SHARED
        RuntimeProbe.cpp
        D3D11ScreenRenderer.cpp
        D3D11ScreenRenderer.h
    )
    target_compile_features(CurPlayScreenBridge PRIVATE cxx_std_17)
    target_compile_definitions(CurPlayScreenBridge PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
    target_include_directories(CurPlayScreenBridge PRIVATE "${SCS_SDK_INCLUDE_DIR}")
    target_link_libraries(CurPlayScreenBridge PRIVATE
        Psapi
        d3d11
        dxgi
        minhook
        CurPlayFrameReader
    )
    set_target_properties(CurPlayScreenBridge PROPERTIES OUTPUT_NAME "CurPlayScreenBridge" PREFIX "")
endif()
