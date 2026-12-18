// Stands in for DirectXTex's private header, which pulls in Direct3D and WIC. BC6HBC7.cpp needs only DirectXMath and
// the standard library from it.
#pragma once
#if !defined(_MSC_VER)
#include <sal.h>
#endif
#include <algorithm>
#include <cassert>
#include <cstdint>
#include <cstring>
#include <DirectXMath.h>
#include <DirectXPackedVector.h>

#ifndef UNREFERENCED_PARAMETER
#define UNREFERENCED_PARAMETER(P) (void)(P)
#endif

namespace DirectX
{
    // From DirectXTex.h: the one compression flag BC6HBC7.cpp reads (BC7 only).
    constexpr uint32_t TEX_COMPRESS_BC7_QUICK = 0x100000;
} // namespace DirectX
