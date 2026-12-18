// Force-included into every source of caelithas_fsr on GCC (CMakeLists.txt): what the SDK's host code takes from MSVC
// and Windows headers without a guard. The bounds-checked string functions copy at most the destination's capacity and
// always terminate, as MSVC's do; a too-long source is truncated rather than aborting.
#pragma once

#ifdef __cplusplus
#include <cmath>
#include <codecvt>
#include <cstdarg>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cwchar>
#include <locale>
#include <math.h>
#include <string>

#include <FidelityFX/host/ffx_types.h>

// The contexts' opaque storage. Their private layouts hold wchar_t names, which are 4 bytes on Linux against 2 on
// Windows, so FSR's no longer fits the SDK's default of 128 Ki uint32 (its static_assert in
// ffxFsr3UpscalerContextCreate). Every translation unit sees this same value: ffx_types.h is guarded, and this header
// comes first in each.
#undef FFX_SDK_DEFAULT_CONTEXT_SIZE
#define FFX_SDK_DEFAULT_CONTEXT_SIZE (1024 * 256)

// The same tokens as ffx_util.h's, which ffx_message.cpp's non-Windows path uses before including it.
#define FFX_UNUSED(x) ((void)(x))

#ifndef _countof
#define _countof(array) (sizeof(array) / sizeof((array)[0]))
#endif

inline int wcscpy_s(wchar_t* destination, size_t capacity, const wchar_t* source)
{
    if (destination == nullptr || capacity == 0)
    {
        return 22;
    }

    size_t i = 0;
    for (; source != nullptr && i + 1 < capacity && source[i] != L'\0'; ++i)
    {
        destination[i] = source[i];
    }

    destination[i] = L'\0';
    return 0;
}

template <size_t N> inline int wcscpy_s(wchar_t (&destination)[N], const wchar_t* source)
{
    return wcscpy_s(destination, N, source);
}

inline int strcpy_s(char* destination, size_t capacity, const char* source)
{
    if (destination == nullptr || capacity == 0)
    {
        return 22;
    }

    size_t i = 0;
    for (; source != nullptr && i + 1 < capacity && source[i] != '\0'; ++i)
    {
        destination[i] = source[i];
    }

    destination[i] = '\0';
    return 0;
}

// MSVC's signature, which the SDK's breadcrumbs call with printf formats: variadic like printf itself.
// NOLINTNEXTLINE(cert-dcl50-cpp, modernize-avoid-variadic-functions)
inline int sprintf_s(char* destination, size_t capacity, const char* format, ...)
{
    va_list arguments;
    va_start(arguments, format);
    const int written = std::vsnprintf(destination, capacity, format, arguments);
    va_end(arguments);
    if (written < 0)
    {
        return -1;
    }

    return static_cast<size_t>(written) < capacity ? written : static_cast<int>(capacity) - 1;
}

// Narrows at most capacity - 1 characters and terminates; the count written includes the terminator. The SDK converts
// only its resources' debug names, which are ASCII, so it narrows by hand rather than through the C locale, which
// std::wcstombs reads unsynchronised; anything beyond ASCII becomes '?'.
inline int wcstombs_s(size_t* converted, char* destination, size_t capacity, const wchar_t* source, size_t)
{
    if (destination == nullptr || capacity == 0)
    {
        return 22;
    }

    size_t written = 0;
    for (; source != nullptr && written + 1 < capacity && source[written] != L'\0'; ++written)
    {
        const wchar_t c = source[written];
        destination[written] = c >= 0 && c < 128 ? static_cast<char>(c) : '?';
    }

    destination[written] = '\0';
    if (converted != nullptr)
    {
        *converted = written + 1;
    }

    return 0;
}
#endif
