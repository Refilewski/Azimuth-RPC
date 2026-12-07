cmake_minimum_required(VERSION 3.25)
# One version for everything: Directory.Build.props.
file(READ "${CMAKE_CURRENT_SOURCE_DIR}/../../Directory.Build.props" AZIMUTHRPC_PROPS)
if(NOT AZIMUTHRPC_PROPS MATCHES "<Version>([0-9]+\\.[0-9]+\\.[0-9]+)")
    message(FATAL_ERROR "Version not found in Directory.Build.props")
endif()
project(AzimuthRPCMod VERSION ${CMAKE_MATCH_1} LANGUAGES CXX RC)
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/../../Directory.Build.props")
configure_file(version.rc.in version.rc @ONLY)
if(NOT WIN32 OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "AzimuthRPC requires Windows x64")
endif()
add_library(AzimuthRPCMod SHARED AzimuthRpcMod.cpp LocationResolver.cpp "${CMAKE_CURRENT_BINARY_DIR}/version.rc")
target_include_directories(AzimuthRPCMod PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/platform-sdk")
target_compile_features(AzimuthRPCMod PRIVATE cxx_std_20)
target_compile_definitions(AzimuthRPCMod PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE)
if(MSVC)
    target_compile_options(AzimuthRPCMod PRIVATE
        "$<$<COMPILE_LANGUAGE:CXX>:/W4;/WX;/permissive-;/EHsc;/Zi>")
    # Symbols for crash reports. The DLL names only the PDB file, not a local path.
    target_link_options(AzimuthRPCMod PRIVATE /DEBUG /OPT:REF /OPT:ICF /INCREMENTAL:NO /PDBALTPATH:AzimuthRPC.pdb)
endif()
# Static runtime: players don't need the Visual C++ Redistributable.
set_target_properties(AzimuthRPCMod PROPERTIES OUTPUT_NAME "AzimuthRPC" PREFIX ""
    MSVC_RUNTIME_LIBRARY MultiThreaded)

# Includes AzimuthRpcMod.cpp to test its internals; build.ps1 runs it.
add_executable(AzimuthRPCNativeTests NativeTests.cpp LocationResolver.cpp)
target_include_directories(AzimuthRPCNativeTests PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/platform-sdk")
target_compile_features(AzimuthRPCNativeTests PRIVATE cxx_std_20)
target_compile_definitions(AzimuthRPCNativeTests PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE)
if(MSVC)
    target_compile_options(AzimuthRPCNativeTests PRIVATE /W4 /WX /permissive- /EHsc)
endif()
set_target_properties(AzimuthRPCNativeTests PROPERTIES MSVC_RUNTIME_LIBRARY MultiThreaded)
