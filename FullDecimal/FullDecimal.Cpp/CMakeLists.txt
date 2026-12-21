cmake_minimum_required(VERSION 3.21)

# FullDecimal C++ (docs/FULLDECIMAL_DESIGN.md). Stage 1b: only the benchmark of the binary mantissa
# against libmpdec; the library itself starts at stage 4.
#
# FullInt comes from this repository (add_subdirectory) unless a parent project already has it.
# libmpdec is for the benchmarks and the reference harness only - FullDecimal never links it.
# Build it from source into out/thirdparty (see FullDecimal/tools/README.md) or point
# FULLDECIMAL_LIBMPDEC_DIR at a directory with mpdecimal.h and the import library.
project(FullDecimal VERSION 0.1.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(NOT TARGET FullInt::FullInt)
    add_subdirectory("${CMAKE_CURRENT_SOURCE_DIR}/../../FullInt.Cpp" fullint EXCLUDE_FROM_ALL)
endif()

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

    # stage 2: the vector harness (FullDecimal/vectors recomputed with libmpdec from C++); a test
    enable_testing()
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
