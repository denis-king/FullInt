cmake_minimum_required(VERSION 3.21)

# FullDecimal C++ (docs/FULLDECIMAL_DESIGN.md): the library (target FullDecimal::FullDecimal, a port
# of FullDecimal.Core; C# is master), its tests on the golden vectors, and the libmpdec benchmark
# and harness of stages 1b / 2.
#
# FullInt comes from this repository (add_subdirectory) unless a parent project already has it, or
# FULLDECIMAL_FIND_FULLINT is on: then an installed FullInt 1.0+ (find_package; the vcpkg port and
# the release archives build this way, so FullDecimal and FullInt are installed side by side).
# Use from another CMake project:
#   cmake --install <build> --prefix <dir> (with FULLDECIMAL_FIND_FULLINT=ON), then
#   find_package(FullDecimal 0.1 CONFIG REQUIRED) and target_link_libraries(app PRIVATE FullDecimal::FullDecimal)
#
# libmpdec is for the benchmarks and the reference harness only - FullDecimal never links it.
# Build it from source into out/thirdparty (see FullDecimal/tools/README.md) or point
# FULLDECIMAL_LIBMPDEC_DIR at a directory with mpdecimal.h and the import library.
project(FullDecimal VERSION 0.1.0 LANGUAGES CXX)
# the pre-release part of this version ("" for a release); with PROJECT_VERSION the version of
# FullDecimal/CHANGELOG.md's "## <version>" and of FullDecimal.Core.csproj (the release workflow
# checks that they agree)
set(FULLDECIMAL_VERSION_SUFFIX "-preview.1")
file(STRINGS "${CMAKE_CURRENT_SOURCE_DIR}/include/fullnumerics/FullDecimalVersion.h" _fd_v REGEX "^#define FULLDECIMAL_VERSION_(MAJOR|MINOR|PATCH) ")
string(REGEX REPLACE ".*MAJOR ([0-9]+).*MINOR ([0-9]+).*PATCH ([0-9]+).*" "\\1.\\2.\\3" _fd_v "${_fd_v}")
if(NOT _fd_v VERSION_EQUAL PROJECT_VERSION)
    message(FATAL_ERROR "include/fullnumerics/FullDecimalVersion.h says ${_fd_v}, project() says ${PROJECT_VERSION}")
endif()

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

option(FULLDECIMAL_FIND_FULLINT "Use an installed FullInt (find_package) instead of the repository's" OFF)
option(FULLDECIMAL_WITH_MPFR "Build the rivals benchmark against MPFR too (needs MPFR and GMP: vcpkg feature 'mpfr', or the system's)" OFF)
option(FULLDECIMAL_INSTALL "Generate the install rules (needs FULLDECIMAL_FIND_FULLINT)" ${FULLDECIMAL_FIND_FULLINT})
option(FULLDECIMAL_BUILD_TESTS "Build the tests, the libmpdec benchmark and harness" ${PROJECT_IS_TOP_LEVEL})

include(GNUInstallDirs)

if(NOT TARGET FullInt::FullInt)
    if(FULLDECIMAL_FIND_FULLINT)
        find_package(FullInt 1.0 CONFIG REQUIRED)
    else()
        add_subdirectory("${CMAKE_CURRENT_SOURCE_DIR}/../../FullInt.Cpp" fullint EXCLUDE_FROM_ALL)
    endif()
endif()

add_library(fulldecimal STATIC src/FullDecimal.cpp)
add_library(FullDecimal::FullDecimal ALIAS fulldecimal)
target_include_directories(fulldecimal PUBLIC
    "$<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>" "$<INSTALL_INTERFACE:${CMAKE_INSTALL_INCLUDEDIR}>")
target_link_libraries(fulldecimal PUBLIC FullInt::FullInt)
target_compile_features(fulldecimal PUBLIC cxx_std_20)
# installed as FullDecimal::FullDecimal; the Debug library gets a d (fulldecimald.lib), as FullInt's
set_target_properties(fulldecimal PROPERTIES EXPORT_NAME FullDecimal DEBUG_POSTFIX d)
if(MSVC)
    target_compile_options(fulldecimal PRIVATE /utf-8 /permissive- /W4 /wd4702)   # C4702: from inlined branches of FullInt.h
else()
    target_compile_options(fulldecimal PRIVATE -Wall -Wextra)
endif()

if(FULLDECIMAL_INSTALL)
    if(NOT FULLDECIMAL_FIND_FULLINT)
        message(FATAL_ERROR "FULLDECIMAL_INSTALL needs FULLDECIMAL_FIND_FULLINT=ON: an installed FullDecimal links an installed FullInt")
    endif()
    include(CMakePackageConfigHelpers)
    set(FULLDECIMAL_CMAKE_DIR "${CMAKE_INSTALL_LIBDIR}/cmake/FullDecimal")
    install(TARGETS fulldecimal EXPORT FullDecimalTargets
        ARCHIVE DESTINATION "${CMAKE_INSTALL_LIBDIR}"
        LIBRARY DESTINATION "${CMAKE_INSTALL_LIBDIR}"
        RUNTIME DESTINATION "${CMAKE_INSTALL_BINDIR}")
    install(FILES include/fullnumerics/FullDecimal.h include/fullnumerics/FullDecimalVersion.h
        DESTINATION "${CMAKE_INSTALL_INCLUDEDIR}/fullnumerics")
    install(FILES "${CMAKE_CURRENT_SOURCE_DIR}/../../LICENSE" DESTINATION "${CMAKE_INSTALL_DATADIR}/doc/FullDecimal")   # MIT
    install(EXPORT FullDecimalTargets NAMESPACE FullDecimal:: DESTINATION "${FULLDECIMAL_CMAKE_DIR}")
    configure_package_config_file(cmake/FullDecimalConfig.cmake.in
        "${CMAKE_CURRENT_BINARY_DIR}/FullDecimalConfig.cmake" INSTALL_DESTINATION "${FULLDECIMAL_CMAKE_DIR}")
    # 0.x: only the same minor satisfies find_package(FullDecimal 0.1) (SemVer: 0.y changes may break)
    write_basic_package_version_file("${CMAKE_CURRENT_BINARY_DIR}/FullDecimalConfigVersion.cmake"
        COMPATIBILITY SameMinorVersion)
    install(FILES "${CMAKE_CURRENT_BINARY_DIR}/FullDecimalConfig.cmake" "${CMAKE_CURRENT_BINARY_DIR}/FullDecimalConfigVersion.cmake"
        DESTINATION "${FULLDECIMAL_CMAKE_DIR}")
endif()

if(NOT FULLDECIMAL_BUILD_TESTS)
    return()
endif()

# the golden vectors (stage 4 operations) and the core cases; needs no libmpdec
enable_testing()
add_executable(fulldecimal_tests tests/fulldecimal_tests.cpp)
target_link_libraries(fulldecimal_tests PRIVATE FullDecimal::FullDecimal)
target_compile_definitions(fulldecimal_tests PRIVATE FULLDECIMAL_VECTORS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/../vectors")
if(MSVC)
    target_compile_options(fulldecimal_tests PRIVATE /utf-8 /permissive-)
endif()
add_test(NAME fulldecimal_tests COMMAND fulldecimal_tests)

set(FULLDECIMAL_LIBMPDEC_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../../out/thirdparty/mpdecimal-src/mpdecimal-4.0.1/libmpdec"
    CACHE PATH "libmpdec (benchmarks and reference harness only): mpdecimal.h and the import library")

# Windows: the DLL built from source (FullDecimal/tools/README.md); elsewhere also the system's
# (Debian / Ubuntu: libmpdec-dev)
find_path(FULLDECIMAL_MPDEC_INCLUDE mpdecimal.h HINTS "${FULLDECIMAL_LIBMPDEC_DIR}")
if(WIN32)
    set(_mpdec_lib "${FULLDECIMAL_LIBMPDEC_DIR}/libmpdec-4.0.1.dll.lib")
    set(_mpdec_dll "${FULLDECIMAL_LIBMPDEC_DIR}/libmpdec-4.0.1.dll")
    if(NOT EXISTS "${_mpdec_lib}")
        set(FULLDECIMAL_MPDEC_INCLUDE FULLDECIMAL_MPDEC_INCLUDE-NOTFOUND)
    endif()
else()
    find_library(_mpdec_lib NAMES mpdec HINTS "${FULLDECIMAL_LIBMPDEC_DIR}")
endif()

if(FULLDECIMAL_MPDEC_INCLUDE AND _mpdec_lib)
    # stage 1b: the cost of the binary mantissa (FullInt) against libmpdec's base-10^19 words
    add_executable(fulldecimal_bench_mpdec bench/mantissa_vs_mpdec.cpp)
    target_include_directories(fulldecimal_bench_mpdec PRIVATE "${FULLDECIMAL_MPDEC_INCLUDE}")
    target_link_libraries(fulldecimal_bench_mpdec PRIVATE FullInt::FullInt "${_mpdec_lib}")
    if(WIN32)
        add_custom_command(TARGET fulldecimal_bench_mpdec POST_BUILD
            COMMAND ${CMAKE_COMMAND} -E copy_if_different "${_mpdec_dll}" "$<TARGET_FILE_DIR:fulldecimal_bench_mpdec>")
    endif()

    # stage 11: the library against libmpdec and (FULLDECIMAL_WITH_MPFR) MPFR
    add_executable(fulldecimal_bench_rivals bench/fulldecimal_vs_rivals.cpp)
    target_include_directories(fulldecimal_bench_rivals PRIVATE "${FULLDECIMAL_MPDEC_INCLUDE}")
    target_link_libraries(fulldecimal_bench_rivals PRIVATE FullDecimal::FullDecimal "${_mpdec_lib}")
    if(FULLDECIMAL_WITH_MPFR)
        find_path(FULLDECIMAL_MPFR_INCLUDE mpfr.h REQUIRED)
        find_library(FULLDECIMAL_MPFR_LIBRARY NAMES mpfr libmpfr REQUIRED)
        find_library(FULLDECIMAL_GMP_LIBRARY NAMES gmp libgmp REQUIRED)
        target_include_directories(fulldecimal_bench_rivals PRIVATE "${FULLDECIMAL_MPFR_INCLUDE}")
        target_link_libraries(fulldecimal_bench_rivals PRIVATE "${FULLDECIMAL_MPFR_LIBRARY}" "${FULLDECIMAL_GMP_LIBRARY}")
        target_compile_definitions(fulldecimal_bench_rivals PRIVATE FULLDECIMAL_WITH_MPFR)
    endif()
    if(WIN32)
        add_custom_command(TARGET fulldecimal_bench_rivals POST_BUILD
            COMMAND ${CMAKE_COMMAND} -E copy_if_different "${_mpdec_dll}" "$<TARGET_FILE_DIR:fulldecimal_bench_rivals>")
    endif()

    # stage 2: the vector harness (FullDecimal/vectors recomputed with libmpdec from C++); a test
    add_executable(fulldecimal_vectors_mpdec tests/vectors_mpdec.cpp)
    target_include_directories(fulldecimal_vectors_mpdec PRIVATE "${FULLDECIMAL_MPDEC_INCLUDE}")
    target_link_libraries(fulldecimal_vectors_mpdec PRIVATE "${_mpdec_lib}")
    target_compile_definitions(fulldecimal_vectors_mpdec PRIVATE FULLDECIMAL_VECTORS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/../vectors")
    if(WIN32)
        add_custom_command(TARGET fulldecimal_vectors_mpdec POST_BUILD
            COMMAND ${CMAKE_COMMAND} -E copy_if_different "${_mpdec_dll}" "$<TARGET_FILE_DIR:fulldecimal_vectors_mpdec>")
    endif()
    add_test(NAME vectors_mpdec COMMAND fulldecimal_vectors_mpdec)
else()
    message(STATUS "FullDecimal: libmpdec not found (FULLDECIMAL_LIBMPDEC_DIR, or the system's); the benchmark and the vector harness are skipped")
endif()
