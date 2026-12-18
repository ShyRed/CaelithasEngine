# The native quality gates every native package applies to its own sources (docs/design/native-code.md). Include it
# from a package's CMakeLists.txt, then:
#
#   caelithas_native_own_sources(<target> <our .cpp files>...)   strict warnings on our shim, never on third-party code
#   caelithas_native_third_party_includes(<target> <dirs>...)    third-party headers as system headers: their warnings
#                                                                stay out of our strict build
#   caelithas_native_sanitize(<target>)                          ASan and UBSan when CAELITHAS_NATIVE_SANITIZE is on
#
# Warning and sanitizer options change diagnostics only: a release build without CAELITHAS_NATIVE_SANITIZE compiles to
# the same bytes with or without them (the packages' fresh-equals-committed checks hold that).
include_guard(GLOBAL)

option(CAELITHAS_NATIVE_TESTS "Build the native test harness and register it with CTest" OFF)
option(CAELITHAS_NATIVE_SANITIZE "Build with AddressSanitizer and UndefinedBehaviorSanitizer (GCC and Clang)" OFF)

if(CAELITHAS_NATIVE_SANITIZE AND MSVC)
  message(FATAL_ERROR "CAELITHAS_NATIVE_SANITIZE is for GCC and Clang; the sanitizer job builds on Linux.")
endif()

function(caelithas_native_own_sources target)
  if(MSVC)
    set(flags /W4 /WX)
  else()
    set(flags -Wall -Wextra -Werror)
  endif()
  foreach(source IN LISTS ARGN)
    set_property(SOURCE ${source} TARGET_DIRECTORY ${target} APPEND PROPERTY COMPILE_OPTIONS ${flags})
  endforeach()
endfunction()

function(caelithas_native_third_party_includes target)
  target_include_directories(${target} SYSTEM PRIVATE ${ARGN})
endfunction()

function(caelithas_native_sanitize target)
  if(NOT CAELITHAS_NATIVE_SANITIZE)
    return()
  endif()
  # Halt on the first report, and keep frame pointers and line tables for stack traces. float-cast-overflow is outside
  # GCC's "undefined" group (Clang's includes it), so it is named.
  set(flags -fsanitize=address,undefined,float-cast-overflow -fno-sanitize-recover=all -fno-omit-frame-pointer -g)
  target_compile_options(${target} PRIVATE ${flags})
  # Lets a harness fail to build if the sanitizers are not actually on.
  target_compile_definitions(${target} PRIVATE CAELITHAS_NATIVE_SANITIZE=1)
  target_link_options(${target} PRIVATE -fsanitize=address,undefined,float-cast-overflow)
endfunction()
