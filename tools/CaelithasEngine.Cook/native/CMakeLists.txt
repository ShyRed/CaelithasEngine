# caelithas_texenc: Cook's native block encoders (docs/design/asset-cook.md, docs/research/texture-import.md).
# Built by .github/workflows/texenc.yml for win-x64 (MSVC) and linux-x64 (GCC); the binaries are committed in
# ../runtimes. Flags keep floating point the same on both: no fused multiply-adds, no SIMD paths in DirectXMath.
cmake_minimum_required(VERSION 3.20)
project(caelithas_texenc CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

add_library(caelithas_texenc SHARED
  texenc.cpp
  vendor/bc7enc_rdo/bc7enc.cpp
  vendor/bc7enc_rdo/rgbcx.cpp
  vendor/DirectXTex/BC6HBC7.cpp)

target_include_directories(caelithas_texenc PRIVATE vendor/bc7enc_rdo vendor/DirectXTex vendor/DirectXMath shim/common)
if(NOT MSVC)
  # Empty SAL annotations; MSVC has its own sal.h.
  target_include_directories(caelithas_texenc PRIVATE shim/gcc)
endif()
target_compile_definitions(caelithas_texenc PRIVATE _XM_NO_INTRINSICS_ NDEBUG)

if(MSVC)
  # /fp:precise is the default; it does not contract a * b + c into FMA unless /fp:contract is given.
  target_compile_options(caelithas_texenc PRIVATE /fp:precise /O2 /W3 /wd4244 /wd4267)
  # The same bytes from every build: /Brepro puts a content hash where the compiler and linker put timestamps, and
  # without /DEBUG no PDB path is written into the DLL.
  target_compile_options(caelithas_texenc PRIVATE /Brepro)
  target_link_options(caelithas_texenc PRIVATE /Brepro /INCREMENTAL:NO)
  set_property(TARGET caelithas_texenc PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded")
else()
  # GCC contracts to FMA by default in GNU mode; bc7enc_rdo's bytes differ from MSVC's without this (slice 1c).
  target_compile_options(caelithas_texenc PRIVATE -ffp-contract=off -fno-fast-math -O2 -include cstdint)
  target_link_options(caelithas_texenc PRIVATE -static-libstdc++ -static-libgcc -Wl,--no-undefined)
endif()
