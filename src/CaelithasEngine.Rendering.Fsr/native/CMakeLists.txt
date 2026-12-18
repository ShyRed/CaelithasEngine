# caelithas_fsr: AMD's FidelityFX FSR 3.1 upscaler and its Vulkan backend behind a flat C interface
# (caelithas_fsr.h), for CaelithasEngine.Rendering.Fsr. Built by .github/workflows/fsr.yml for win-x64 (MSVC) and
# linux-x64 (GCC); the binaries are committed in ../runtimes. Our sources (caelithas_fsr.cpp, the headers, compat/,
# tests/) take the native quality gates in cmake/CaelithasNative.cmake; the SDK's sources keep their own warnings.
#
# The configure step fetches the FidelityFX SDK and Khronos's Vulkan-Headers at their pinned commits into the build
# tree, unless FFX_SDK_DIR (the SDK's sdk/ folder) and VULKAN_HEADERS_DIR (Vulkan-Headers' include/) name a checkout.
# The upscaler's shader permutation headers come only from the SDK's shader compiler, which runs on Windows
# (generate-shaders.sh): FFX_SHADER_DIR names them. Without them, which only CAELITHAS_NATIVE_TESTS allows, the library
# builds with a stand-in for its shader blobs (tests/no_shader_blobs.cpp), enough for the harness, which creates no
# context.
cmake_minimum_required(VERSION 3.20)
project(caelithas_fsr CXX)
include(${CMAKE_CURRENT_LIST_DIR}/../../../cmake/CaelithasNative.cmake)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

# FidelityFX SDK v1.1.4 (FSR 3.1.4), the last release with the Vulkan backend's source; Vulkan-Headers at tag
# vulkan-sdk-1.4.363.0. .github/workflows/fsr.yml pins the same commits.
set(CAELITHAS_FSR_FFX_COMMIT c6efa6bf7f2027b3ec94f28578bb5965eabb9e55)
set(CAELITHAS_FSR_VULKAN_HEADERS_COMMIT 6802bb4733b63ed5efd3adb308a6c885ef180ea1)

# A shallow, blobless fetch of one commit, checking out only the folders given: the SDK's whole tree is hundreds of MB.
function(caelithas_fsr_fetch dir url commit)
  if(EXISTS "${dir}/.caelithas-${commit}")
    return()
  endif()
  find_package(Git REQUIRED)
  file(REMOVE_RECURSE "${dir}")
  foreach(step IN ITEMS
      "init;-q;${dir}"
      "-C;${dir};remote;add;origin;${url}"
      "-C;${dir};sparse-checkout;set;--no-cone;${ARGN}"
      "-C;${dir};fetch;-q;--depth;1;--filter=blob:none;origin;${commit}"
      "-C;${dir};checkout;-q;FETCH_HEAD")
    execute_process(COMMAND "${GIT_EXECUTABLE}" ${step} COMMAND_ERROR_IS_FATAL ANY)
  endforeach()
  file(TOUCH "${dir}/.caelithas-${commit}")
endfunction()

if(NOT FFX_SDK_DIR)
  caelithas_fsr_fetch("${CMAKE_BINARY_DIR}/fidelityfx-sdk" https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK.git
    ${CAELITHAS_FSR_FFX_COMMIT} /sdk/include/ /sdk/src/shared/ /sdk/src/backends/shared/ /sdk/src/backends/vk/
    /sdk/src/components/fsr3upscaler/)
  set(FFX_SDK_DIR "${CMAKE_BINARY_DIR}/fidelityfx-sdk/sdk")
endif()
if(NOT VULKAN_HEADERS_DIR)
  caelithas_fsr_fetch("${CMAKE_BINARY_DIR}/vulkan-headers" https://github.com/KhronosGroup/Vulkan-Headers.git
    ${CAELITHAS_FSR_VULKAN_HEADERS_COMMIT} /include/)
  set(VULKAN_HEADERS_DIR "${CMAKE_BINARY_DIR}/vulkan-headers/include")
endif()
if(NOT FFX_SHADER_DIR AND NOT CAELITHAS_NATIVE_TESTS)
  message(FATAL_ERROR "Set FFX_SHADER_DIR to the upscaler's permutation headers (generate-shaders.sh, or fsr.yml's fsr-shaders artifact).")
endif()

set(FFX ${FFX_SDK_DIR})
set(FFX_SOURCES
  ${FFX}/src/shared/ffx_assert.cpp
  ${FFX}/src/shared/ffx_message.cpp
  ${FFX}/src/shared/ffx_object_management.cpp
  ${FFX}/src/shared/ffx_breadcrumbs_list.cpp
  ${FFX}/src/backends/vk/ffx_vk.cpp
  ${FFX}/src/backends/shared/ffx_shader_blobs.cpp
  ${FFX}/src/components/fsr3upscaler/ffx_fsr3upscaler.cpp)
if(FFX_SHADER_DIR)
  list(APPEND FFX_SOURCES ${FFX}/src/backends/shared/blob_accessors/ffx_fsr3upscaler_shaderblobs.cpp)
  set(SHADER_BLOBS)
else()
  set(SHADER_BLOBS tests/no_shader_blobs.cpp)
endif()

add_library(caelithas_fsr SHARED caelithas_fsr.cpp ${SHADER_BLOBS} ${FFX_SOURCES})
caelithas_native_own_sources(caelithas_fsr caelithas_fsr.cpp ${SHADER_BLOBS})
caelithas_native_third_party_includes(caelithas_fsr ${VULKAN_HEADERS_DIR} ${FFX}/include ${FFX}/src/shared
  ${FFX}/src/backends/shared ${FFX}/src/backends/shared/blob_accessors ${FFX}/src/components ${FFX_SHADER_DIR})
# FFX_FSR3UPSCALER selects the one component's shader blobs; no other FidelityFX effect is built.
target_compile_definitions(caelithas_fsr PRIVATE FFX_FSR3UPSCALER NDEBUG _UNICODE UNICODE CAELITHAS_FSR_BUILD)

if(MSVC)
  target_compile_options(caelithas_fsr PRIVATE /O2 /bigobj /utf-8)
  # The SDK's own warning level; caelithas_fsr.cpp takes /W4 /WX above.
  set_source_files_properties(${FFX_SOURCES} PROPERTIES COMPILE_OPTIONS "/W3;/wd4244;/wd4267;/wd4996")
  # The same bytes from every build, as caelithas_texenc: a content hash for timestamps, no PDB path.
  target_compile_options(caelithas_fsr PRIVATE /Brepro)
  target_link_options(caelithas_fsr PRIVATE /Brepro /INCREMENTAL:NO)
  set_property(TARGET caelithas_fsr PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded")
else()
  target_compile_definitions(caelithas_fsr PRIVATE FFX_GCC)
  target_compile_options(caelithas_fsr PRIVATE -O2 -include ${CMAKE_CURRENT_SOURCE_DIR}/compat/gcc/caelithas_fsr_compat.h
    -ffile-prefix-map=${FFX_SDK_DIR}=ffx -ffile-prefix-map=${CMAKE_CURRENT_SOURCE_DIR}=native)
  # The Vulkan backend packs its arrays into one scratch buffer at 4-byte alignment (ffx_vk.cpp,
  # CreateBackendContextVK); with Linux's 4-byte wchar_t they no longer land on 16 bytes, and vectorised stores into
  # them, which assume their types' alignment, fault. No vectorising: every store stays a scalar one.
  target_compile_options(caelithas_fsr PRIVATE -fno-tree-vectorize -fno-tree-slp-vectorize)
  set_source_files_properties(${FFX_SOURCES} PROPERTIES COMPILE_OPTIONS "-w;-Wno-narrowing")
  target_link_options(caelithas_fsr PRIVATE -static-libstdc++ -static-libgcc)
  if(NOT CAELITHAS_NATIVE_SANITIZE)
    # -Bsymbolic: the Vulkan prototypes caelithas_fsr.cpp defines bind inside the library, never to the loader's. Clang
    # links the sanitizer runtimes into the executable only, so a sanitized library leaves their symbols open.
    target_link_options(caelithas_fsr PRIVATE -Wl,--no-undefined -Wl,-Bsymbolic)
  endif()
endif()
caelithas_native_sanitize(caelithas_fsr)

if(CAELITHAS_NATIVE_TESTS)
  enable_testing()
  add_executable(fsr_tests tests/fsr_tests.cpp)
  target_link_libraries(fsr_tests PRIVATE caelithas_fsr)
  target_include_directories(fsr_tests PRIVATE .)
  caelithas_native_third_party_includes(fsr_tests ${VULKAN_HEADERS_DIR})
  caelithas_native_own_sources(fsr_tests tests/fsr_tests.cpp)
  caelithas_native_sanitize(fsr_tests)
  add_test(NAME fsr COMMAND fsr_tests)
endif()
