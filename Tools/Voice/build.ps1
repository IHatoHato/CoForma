param([string]$AndroidPlayer = 'E:/Unity/6000.6.8f1/Editor/Data/PlaybackEngines/AndroidPlayer')
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot/../.."
$bin = "$AndroidPlayer/SDK/cmake/3.22.1/bin"
$env:Path = "$bin;$env:Path"
$source = (Resolve-Path Temp/whisper.cpp-1.7.6).Path.Replace('\','/')
$common = @('-G','Ninja','-S','Tools/Voice',"-DWHISPER_DIR=$source",'-DCMAKE_BUILD_TYPE=Release')
cmake @common -B Temp/voice-arm "-DCMAKE_TOOLCHAIN_FILE=$AndroidPlayer/NDK/build/cmake/android.toolchain.cmake" -DANDROID_ABI=arm64-v8a -DANDROID_PLATFORM=android-29 -DANDROID_STL=c++_static "-DGGML_CPU_ARM_ARCH=armv8.2-a+fp16+dotprod"
if ($LASTEXITCODE) { throw 'Android configure failed' }
cmake --build Temp/voice-arm --target CoFormaVoice -j 6
if ($LASTEXITCODE) { throw 'Android build failed' }
New-Item -ItemType Directory -Force Assets/Plugins/Android/arm64-v8a,Assets/Plugins/x86_64 | Out-Null
& "$AndroidPlayer/NDK/toolchains/llvm/prebuilt/windows-x86_64/bin/llvm-strip.exe" --strip-unneeded Temp/voice-arm/libCoFormaVoice.so -o Assets/Plugins/Android/arm64-v8a/libCoFormaVoice.so
$env:Path = "$pwd/Temp/llvm-mingw-20250613-ucrt-x86_64/bin;$env:Path"
cmake @common -B Temp/voice-mingw -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ -DCMAKE_SHARED_LINKER_FLAGS=-static -DCMAKE_SHARED_LIBRARY_PREFIX=
if ($LASTEXITCODE) { throw 'Windows configure failed' }
cmake --build Temp/voice-mingw --target CoFormaVoice -j 6
if ($LASTEXITCODE) { throw 'Windows build failed' }
Copy-Item Temp/voice-mingw/*CoFormaVoice.dll Assets/Plugins/x86_64/CoFormaVoice.dll



