#!/usr/bin/env bash
# Generates the FSR 3.1 upscaler's Vulkan permutation headers the way the FidelityFX SDK's own build does
# (sdk/src/backends/vk/CMakeShadersFSR3Upscaler.txt, sdk/include/FidelityFX/gpu/CMakeCompileShaders.txt): its shader
# compiler, FidelityFX_SC.exe, runs its glslangValidator.exe over each pass with the same arguments, four times per pass
# (wave32 and wave64 names, FP32 and FP16). Both tools come from the pinned SDK checkout; they run on Windows only, so
# .github/workflows/fsr.yml runs this on windows-latest and hands the headers to the Linux build. One thread: with more,
# the compiler numbers each pass's unique shaders in the order its threads finish, and the headers change from run to run.
#   generate-shaders.sh <sdk folder> <output folder>
set -euo pipefail

# Absolute paths in Windows form (C:/...), which FidelityFX_SC.exe and glslangValidator.exe take.
absolute() { local path; path=$(cd "$1" && pwd); if command -v cygpath >/dev/null; then cygpath -m "$path"; else echo "$path"; fi; }
mkdir -p "$2"
sdk=$(absolute "$1")
out=$(absolute "$2")
sc="$sdk/tools/binary_store/FidelityFX_SC.exe"
glslang="$sdk/tools/binary_store/glslangValidator.exe"
gpu="$sdk/include/FidelityFX/gpu"

base=(-reflection -deps=gcc -DFFX_GPU=1
  -DFFX_FSR3UPSCALER_OPTION_UPSAMPLE_SAMPLERS_USE_DATA_HALF=0
  -DFFX_FSR3UPSCALER_OPTION_ACCUMULATE_SAMPLERS_USE_DATA_HALF=0
  -DFFX_FSR3UPSCALER_OPTION_REPROJECT_SAMPLERS_USE_DATA_HALF=1
  -DFFX_FSR3UPSCALER_OPTION_POSTPROCESSLOCKSTATUS_SAMPLERS_USE_DATA_HALF=0
  -DFFX_FSR3UPSCALER_OPTION_UPSAMPLE_USE_LANCZOS_TYPE=2)
api=(-compiler=glslang -e CS --target-env vulkan1.2 -S comp -Os -DFFX_GLSL=1)
permutations=(
  "-DFFX_FSR3UPSCALER_OPTION_REPROJECT_USE_LANCZOS_TYPE={0,1}"
  "-DFFX_FSR3UPSCALER_OPTION_HDR_COLOR_INPUT={0,1}"
  "-DFFX_FSR3UPSCALER_OPTION_LOW_RESOLUTION_MOTION_VECTORS={0,1}"
  "-DFFX_FSR3UPSCALER_OPTION_JITTERED_MOTION_VECTORS={0,1}"
  "-DFFX_FSR3UPSCALER_OPTION_INVERTED_DEPTH={0,1}"
  "-DFFX_FSR3UPSCALER_OPTION_APPLY_SHARPENING={0,1}")
includes=("-I$gpu" "-I$gpu/fsr3upscaler")

for shader in "$sdk"/src/backends/vk/shaders/fsr3upscaler/*.glsl; do
  name=$(basename "$shader" .glsl)
  for variant in ":0" "_wave64:0" "_16bit:1" "_wave64_16bit:1"; do
    suffix=${variant%%:*}
    half=${variant##*:}
    echo "$name$suffix"
    "$sc" -glslangexe="$glslang" -num-threads=1 "${base[@]}" "${api[@]}" "${permutations[@]}" -name="$name$suffix" -DFFX_HALF="$half" \
      "${includes[@]}" -output="$out" "$shader"
  done
done

ls "$out"/*.h | wc -l
