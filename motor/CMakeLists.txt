# Version recortada para iPhone Mirror Pro: solo la biblioteca de captura.
cmake_minimum_required(VERSION 3.25)
project(iPhoneMirror VERSION 1.8.6 LANGUAGES CXX)
set(IPHONEMIRROR_VERSION "${PROJECT_VERSION}-pre3-imp1")
set(IPHONEMIRROR_FILE_VERSION "1,8,6,0")
configure_file("${CMAKE_CURRENT_SOURCE_DIR}/src/Core/resources/iPhoneMirror.Core.rc.in"
    "${CMAKE_CURRENT_BINARY_DIR}/src/Core/iPhoneMirror.Core.rc" @ONLY)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
add_subdirectory(src/Core)
