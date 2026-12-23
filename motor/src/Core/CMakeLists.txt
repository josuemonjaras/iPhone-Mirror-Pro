set(IPHONEMIRROR_CORE_SOURCES
    "${CMAKE_BINARY_DIR}/src/Core/iPhoneMirror.Core.rc"
    src/CoreApi.cpp
    src/Logging.cpp
    src/Protocol/Plist.cpp
    src/Protocol/QuickTimePacket.cpp
    src/Protocol/QuickTimeSession.cpp
    src/Transport/Socket.cpp
    src/Transport/UsbMuxClient.cpp
    src/Transport/QtUsbTransport.cpp
    src/Transport/LibUsb0Transport.cpp
    src/Transport/WinUsbTransport.cpp
    src/Device/AppleUsbDiscovery.cpp
    src/Device/DeviceManager.cpp
    src/Capture/CaptureSession.cpp
    src/Capture/UsbOrientationMonitor.cpp
    src/Capture/WirelessReceiverHub.cpp
    src/Capture/WirelessCaptureSession.cpp
    src/Media/H264.cpp
    src/Media/BundledH264Decoder.cpp
    src/Media/CoreMedia.cpp
    src/Media/MediaFoundationDecoder.cpp
    src/Media/ScreenContentGeometry.cpp
    src/Audio/WasapiRenderer.cpp
    src/Renderer/D3D11PreviewRenderer.cpp
    src/Renderer/FrameGenerator.cpp
)

add_library(iPhoneMirror.Core SHARED ${IPHONEMIRROR_CORE_SOURCES})

target_compile_definitions(iPhoneMirror.Core PRIVATE
    IPHONEMIRROR_CORE_EXPORTS
    IPHONEMIRROR_CORE_VERSION="${IPHONEMIRROR_VERSION}"
    UNICODE
    _UNICODE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
)

target_compile_options(iPhoneMirror.Core PRIVATE
    /W4
    /permissive-
    /utf-8
    /EHsc
)

target_include_directories(iPhoneMirror.Core
    PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/include
    PRIVATE
        ${CMAKE_CURRENT_SOURCE_DIR}/src
        ${PROJECT_SOURCE_DIR}/src/WirelessHost
        ${PROJECT_SOURCE_DIR}/third_party/libusb/include
        ${PROJECT_SOURCE_DIR}/third_party/libusb-win32/include
)

target_link_libraries(iPhoneMirror.Core PRIVATE
    ws2_32
    bcrypt
    setupapi
    cfgmgr32
    advapi32
    shell32
    mfplat
    mf
    mfuuid
    wmcodecdspuuid
    d3d11
    d3d12
    d3dcompiler
    dcomp
    dxgi
    ole32
    avrt
    winhttp
    winusb
    delayimp
    "${PROJECT_SOURCE_DIR}/third_party/libusb/lib/x64/libusb-1.0.lib"
    "${PROJECT_SOURCE_DIR}/third_party/libusb-win32/lib/x64/libusb0-dynamic.lib"
)
target_link_options(iPhoneMirror.Core PRIVATE /DELAYLOAD:libusb0.dll)

add_custom_command(TARGET iPhoneMirror.Core POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
        ${PROJECT_SOURCE_DIR}/third_party/libusb/bin/x64/libusb-1.0.dll
        $<TARGET_FILE_DIR:iPhoneMirror.Core>/libusb-1.0.dll
)

set_target_properties(iPhoneMirror.Core PROPERTIES
    OUTPUT_NAME "iPhoneMirror.Core"
    WINDOWS_EXPORT_ALL_SYMBOLS OFF
)

