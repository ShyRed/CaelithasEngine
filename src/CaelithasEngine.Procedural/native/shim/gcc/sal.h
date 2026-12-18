// Empty SAL annotations for compilers other than MSVC, so DirectXMath and DirectXTex build with GCC.
#pragma once
// SAL's names are reserved identifiers by design: these stand in for the ones MSVC's own sal.h defines.
// NOLINTBEGIN(bugprone-reserved-identifier,cert-dcl37-c,cert-dcl51-cpp)
#define _In_
#define _In_opt_
#define _In_reads_(x)
#define _In_reads_bytes_(x)
#define _In_range_(a, b)
#define _Out_
#define _Out_opt_
#define _Out_writes_(x)
#define _Out_writes_all_(x)
#define _Out_writes_bytes_(x)
#define _Inout_
#define _Inout_updates_all_(x)
#define _Use_decl_annotations_
#define _Analysis_assume_(x)
#define _Success_(x)
// NOLINTEND(bugprone-reserved-identifier,cert-dcl37-c,cert-dcl51-cpp)
