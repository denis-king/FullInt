cmake_minimum_required(VERSION 3.21)

# FullInt C++ library: the same asm kernels as the .NET package (FullInt.Asm/Sources),
# linked statically into the C++ binary - no DLL and no interop on a kernel call.
# The upper layer (src/, include/fullnumerics/) is a port of FullInt.Core (C# is the master).
#
# Use from another CMake project (docs/CPP_INSTALL.md):
#   cmake --install <build> --prefix <dir>, then  find_package(FullInt 1.0 CONFIG REQUIRED)
#   or add_subdirectory(<repo>/FullInt.Cpp) / FetchContent (SOURCE_SUBDIR FullInt.Cpp)
#   and in every case                              target_link_libraries(app PRIVATE FullInt::FullInt)
project(FullInt VERSION 1.0.0 LANGUAGES CXX)
# the pre-release part of this version ("" for a release): PROJECT_VERSION and it make the version
# of CHANGELOG.md's "## <version>", the NuGet package's (FullInt.Core.csproj) and the one a tuning
# profile records - the publish workflow checks that the three agree
set(FULLINT_VERSION_SUFFIX "-preview.3")
# include/fullnumerics/Version.h carries the same numbers for the compiler
file(STRINGS "${CMAKE_CURRENT_SOURCE_DIR}/include/fullnumerics/Version.h" _fullint_v REGEX "^#define FULLINT_VERSION_(MAJOR|MINOR|PATCH) ")
string(REGEX REPLACE ".*MAJOR ([0-9]+).*MINOR ([0-9]+).*PATCH ([0-9]+).*" "\\1.\\2.\\3" _fullint_v "${_fullint_v}")
if(NOT _fullint_v VERSION_EQUAL PROJECT_VERSION)
    message(FATAL_ERROR "include/fullnumerics/Version.h says ${_fullint_v}, project() says ${PROJECT_VERSION}")
endif()

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(FULLINT_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/..")

option(FULLINT_WITH_GMP "Build the tests and benchmarks against GMP (needs GMP: vcpkg feature 'gmp')" OFF)
# a subproject (add_subdirectory / FetchContent) builds the library only, and installs nothing
# unless asked
option(FULLINT_BUILD_TOOLS "Build the kernel tests and probes (ARM64)" ${PROJECT_IS_TOP_LEVEL})
option(FULLINT_INSTALL "Generate the install rules (cmake --install, find_package(FullInt))" ${PROJECT_IS_TOP_LEVEL})

include(GNUInstallDirs)
set(FULLINT_INCLUDE_DIRS "$<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>" "$<INSTALL_INTERFACE:${CMAKE_INSTALL_INCLUDEDIR}>")

if(MSVC)
    add_compile_options($<$<COMPILE_LANGUAGE:CXX>:/utf-8> $<$<COMPILE_LANGUAGE:CXX>:/permissive->)
endif()

# ----------------------------------------------------------------------------
# asm kernels
# ----------------------------------------------------------------------------
# Windows x64 / x86 (NASM win64 / win32) and Linux x64 (NASM elf64, the System V entries of abi.inc);
# ARM64 (AArch64, any OS): GNU-syntax asm (Sources/arm64) over the portable C++ kernels
# (src/kernels_generic.cpp: the reference, the ..._generic names)
string(TOLOWER "${CMAKE_SYSTEM_PROCESSOR}" FULLINT_PROCESSOR)
# (a 32-bit ARM userland on a 64-bit kernel - an armhf container on an AArch64 host - reports
# aarch64: the pointer size decides)
if(FULLINT_PROCESSOR MATCHES "^(aarch64|arm64|arm|armv[78].*|armhf)$" AND CMAKE_SIZEOF_VOID_P EQUAL 8)
    set(FULLINT_ARCH arm64)
elseif(FULLINT_PROCESSOR MATCHES "^(aarch64|arm64|arm|armv[78].*|armhf)$")
    set(FULLINT_ARCH arm32)   # ARMv7-A (AArch32): Linux armhf, Raspberry Pi OS 32-bit, old Android
elseif(CMAKE_SIZEOF_VOID_P EQUAL 8)
    set(FULLINT_ARCH x64)
else()
    set(FULLINT_ARCH x86)
    # (32-bit COFF names carry a leading underscore: the sources put it, abi86.inc)
endif()

if(FULLINT_ARCH STREQUAL "arm64" OR FULLINT_ARCH STREQUAL "arm32")
    # the ARM kernels (GNU syntax, assembler directives only: abi.inc) and the portable C++
    # ones under ..._generic names (kernels_generic.cpp; FULLINT_ARM64_ASM / FULLINT_ARM32_ASM=0:
    # C++ only, the A/B reference build)
    if(FULLINT_ARCH STREQUAL "arm64")
        option(FULLINT_ARM64_ASM "Build the AArch64 asm kernels (OFF: the portable C++ ones only)" ON)
        set(FULLINT_ARM_ASM_ON ${FULLINT_ARM64_ASM})
        set(FULLINT_ARM_ASM_DEF FULLINT_ARM64_ASM)
    else()
        option(FULLINT_ARM32_ASM "Build the ARMv7 asm kernels (OFF: the portable C++ ones only)" ON)
        set(FULLINT_ARM_ASM_ON ${FULLINT_ARM32_ASM})
        set(FULLINT_ARM_ASM_DEF FULLINT_ARM32_ASM)
    endif()
    set(FULLINT_ASM_DIR "${FULLINT_ROOT}/FullInt.Asm/Sources/${FULLINT_ARCH}")
    set(FULLINT_ASM_SOURCES)
    if(FULLINT_ARM_ASM_ON)
        enable_language(ASM)
        file(GLOB FULLINT_ASM_SOURCES CONFIGURE_DEPENDS "${FULLINT_ASM_DIR}/*.s")
    endif()
    add_library(fullint_kernels STATIC src/kernels_generic.cpp src/ntt_portable.cpp ${FULLINT_ASM_SOURCES})
    target_include_directories(fullint_kernels PUBLIC ${FULLINT_INCLUDE_DIRS})
    target_compile_definitions(fullint_kernels PUBLIC ${FULLINT_ARM_ASM_DEF}=$<BOOL:${FULLINT_ARM_ASM_ON}>)
    # .include "abi.inc" (from the sources' directory); the object format for the macros there
    set(FULLINT_ASM_FLAGS "-Wa,-I${FULLINT_ASM_DIR}")
    if(APPLE)
        list(APPEND FULLINT_ASM_FLAGS "-Wa,--defsym,FULLINT_MACHO=1")
    elseif(WIN32)
        list(APPEND FULLINT_ASM_FLAGS "-Wa,--defsym,FULLINT_COFF=1")
    endif()
    if(CMAKE_ASM_COMPILER_ID MATCHES "Clang")   # (clang names every C flag a .s file does not use)
        list(APPEND FULLINT_ASM_FLAGS "-Wno-unused-command-line-argument")
    endif()
    foreach(flag IN LISTS FULLINT_ASM_FLAGS)
        target_compile_options(fullint_kernels PRIVATE "$<$<COMPILE_LANGUAGE:ASM>:${flag}>")
    endforeach()
    add_library(FullInt::kernels ALIAS fullint_kernels)
else()
if(NOT WIN32 AND NOT (CMAKE_SYSTEM_NAME STREQUAL "Linux" AND FULLINT_ARCH STREQUAL "x64"))
    message(FATAL_ERROR "FullInt.Cpp: Windows x64 / x86, Linux x64, ARM64 and ARMv7 so far")
endif()
if(WIN32 AND NOT CMAKE_ASM_NASM_COMPILER AND EXISTS "${FULLINT_ROOT}/Tools/nasm/nasm.exe")   # elsewhere: the system NASM
    set(CMAKE_ASM_NASM_COMPILER "${FULLINT_ROOT}/Tools/nasm/nasm.exe")
endif()
enable_language(ASM_NASM)

set(FULLINT_ASM_DIR "${FULLINT_ROOT}/FullInt.Asm/Sources/${FULLINT_ARCH}")
file(GLOB FULLINT_ASM_SOURCES CONFIGURE_DEPENDS "${FULLINT_ASM_DIR}/*.asm")

add_library(fullint_kernels STATIC ${FULLINT_ASM_SOURCES})
# archive with the C++ toolchain's librarian (CMake's ASM_NASM archive rule is the ar one)
set_target_properties(fullint_kernels PROPERTIES LINKER_LANGUAGE CXX)
target_include_directories(fullint_kernels PUBLIC ${FULLINT_INCLUDE_DIRS})
# FULLINT_CPP: the kernels built into the C++ library (they may jump on to its C++ paths; the C#
# library's native DLL is assembled without it)
target_compile_options(fullint_kernels PRIVATE
    $<$<COMPILE_LANGUAGE:ASM_NASM>:-I${FULLINT_ASM_DIR}/>
    $<$<COMPILE_LANGUAGE:ASM_NASM>:-DFULLINT_CPP>)
if(FULLINT_ARCH STREQUAL "x86")
    # the NASM objects carry no SafeSEH table (the DLL is linked with /safeseh:no as well)
    target_link_options(fullint_kernels INTERFACE /SAFESEH:NO)
endif()
add_library(FullInt::kernels ALIAS fullint_kernels)
endif()

# ----------------------------------------------------------------------------
# the library: FullInt and its engine
# ----------------------------------------------------------------------------
add_library(fullint STATIC
    src/FullIntEngine.cpp
    src/FullIntEngine.Decimal.cpp
    src/BurnikelZiegler.cpp
    src/NewtonDivision.cpp
    src/Karatsuba.cpp
    src/Toom3.cpp
    src/Toom4.cpp
    src/Toom6.cpp
    src/Toom8.cpp
    src/ShortProduct.cpp
    src/Ntt.cpp
    src/Fft.cpp
    src/Tuning.cpp
    src/TuningRun.cpp
    src/NumberTheory.cpp
    src/Gmp.cpp
    src/DecimalDigits.cpp
    src/Rounding.cpp
    src/Sqrt.cpp
    src/ExtendedGcd.cpp
    src/Root.cpp
    src/Gcd.cpp
    src/ModPow.cpp
    src/Words.cpp)
target_link_libraries(fullint PUBLIC FullInt::kernels)
# the version a profile's section records (Tuning::LibraryVersion: another version's is tuned again)
set_source_files_properties(src/Tuning.cpp PROPERTIES COMPILE_DEFINITIONS "FULLINT_VERSION_STRING=\"${PROJECT_VERSION}${FULLINT_VERSION_SUFFIX}\"")
target_compile_features(fullint PUBLIC cxx_std_20)   # the headers need C++20 (span, concepts, <=>)
add_library(FullInt::fullint ALIAS fullint)
add_library(FullInt::FullInt ALIAS fullint)          # the name users link (as find_package gives it)
# installed as FullInt::FullInt and FullInt::kernels; the Debug libraries get a d (fullintd.lib):
# MSVC's Debug and Release runtimes do not mix, so both configurations can be installed side by side
set_target_properties(fullint PROPERTIES EXPORT_NAME FullInt DEBUG_POSTFIX d)
set_target_properties(fullint_kernels PROPERTIES EXPORT_NAME kernels DEBUG_POSTFIX d)

if(FULLINT_INSTALL)
    include(CMakePackageConfigHelpers)
    set(FULLINT_CMAKE_DIR "${CMAKE_INSTALL_LIBDIR}/cmake/FullInt")
    install(TARGETS fullint fullint_kernels EXPORT FullIntTargets
        ARCHIVE DESTINATION "${CMAKE_INSTALL_LIBDIR}"
        LIBRARY DESTINATION "${CMAKE_INSTALL_LIBDIR}"
        RUNTIME DESTINATION "${CMAKE_INSTALL_BINDIR}")
    # every header: FullInt.h includes the core's (FullIntCore.h, kernels.h, Cpu.h, FullHelper.h)
    install(DIRECTORY include/fullnumerics DESTINATION "${CMAKE_INSTALL_INCLUDEDIR}")
    install(FILES "${FULLINT_ROOT}/LICENSE" DESTINATION "${CMAKE_INSTALL_DATADIR}/doc/FullInt")   # MIT
    install(EXPORT FullIntTargets NAMESPACE FullInt:: DESTINATION "${FULLINT_CMAKE_DIR}")
    configure_package_config_file(cmake/FullIntConfig.cmake.in
        "${CMAKE_CURRENT_BINARY_DIR}/FullIntConfig.cmake" INSTALL_DESTINATION "${FULLINT_CMAKE_DIR}")
    # 1.x satisfies find_package(FullInt 1.0); the architecture must match (a 32-bit build is not
    # offered to a 64-bit project)
    write_basic_package_version_file("${CMAKE_CURRENT_BINARY_DIR}/FullIntConfigVersion.cmake"
        COMPATIBILITY SameMajorVersion)
    install(FILES "${CMAKE_CURRENT_BINARY_DIR}/FullIntConfig.cmake" "${CMAKE_CURRENT_BINARY_DIR}/FullIntConfigVersion.cmake"
        DESTINATION "${FULLINT_CMAKE_DIR}")
endif()

# the ARM kernels (AArch64, ARMv7) against the portable C++ ones (no GMP: quick under QEMU)
if(((FULLINT_ARCH STREQUAL "arm64" AND FULLINT_ARM64_ASM) OR (FULLINT_ARCH STREQUAL "arm32" AND FULLINT_ARM32_ASM))
   AND FULLINT_BUILD_TOOLS)
    add_executable(fullint_arm64_kernels tests/arm64_kernels.cpp)
    find_package(Threads REQUIRED)   # (the test's watchdog)
    target_link_libraries(fullint_arm64_kernels PRIVATE FullInt::kernels Threads::Threads)
    add_executable(fullint_ntt_parts EXCLUDE_FROM_ALL bench/ntt_parts.cpp)   # the NTT kernels one by one
    target_link_libraries(fullint_ntt_parts PRIVATE FullInt::kernels)
    add_executable(fullint_mul_probe EXCLUDE_FROM_ALL bench/mul_probe.cpp)   # the multipliers' latency / throughput
    add_executable(fullint_neon_mul_probe EXCLUDE_FROM_ALL bench/neon_mul_probe.cpp)   # a NEON product prototype
    target_link_libraries(fullint_neon_mul_probe PRIVATE FullInt::kernels)
endif()

# the tuner: measures this CPU, writes the profile (fullnumerics::Tuning::Tune)
add_executable(fullint_tune EXCLUDE_FROM_ALL bench/tune.cpp)
target_link_libraries(fullint_tune PRIVATE FullInt::fullint)

add_executable(fullint_kara_tune EXCLUDE_FROM_ALL bench/kara_tune.cpp)
target_link_libraries(fullint_kara_tune PRIVATE FullInt::fullint)

# ----------------------------------------------------------------------------
# tests and benchmarks (GMP is the reference)
# ----------------------------------------------------------------------------
if(FULLINT_WITH_GMP)
    find_path(GMP_INCLUDE_DIR gmp.h REQUIRED)
    find_library(GMP_LIBRARY NAMES gmp libgmp REQUIRED)
    find_library(GMPXX_LIBRARY NAMES gmpxx libgmpxx)

    enable_testing()
    add_executable(fullint_tests tests/fullint_tests.cpp)
    target_include_directories(fullint_tests PRIVATE "${GMP_INCLUDE_DIR}")
    target_link_libraries(fullint_tests PRIVATE FullInt::fullint "${GMP_LIBRARY}")
    add_test(NAME fullint_tests COMMAND fullint_tests)

    add_executable(fullint_bench_api bench/api_vs_gmp.cpp)
    target_include_directories(fullint_bench_api PRIVATE "${GMP_INCLUDE_DIR}")
    target_link_libraries(fullint_bench_api PRIVATE FullInt::fullint "${GMP_LIBRARY}")

    if(WIN32 AND FULLINT_ARCH STREQUAL "x64")   # the kernel benchmark compares 64-bit limbs with GMP's
        add_executable(fullint_bench_kernels bench/kernels_vs_gmp.cpp)
        target_include_directories(fullint_bench_kernels PRIVATE "${GMP_INCLUDE_DIR}")
        target_link_libraries(fullint_bench_kernels PRIVATE FullInt::kernels "${GMP_LIBRARY}")
    endif()
endif()
