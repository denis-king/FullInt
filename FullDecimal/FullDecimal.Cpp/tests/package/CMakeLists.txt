cmake_minimum_required(VERSION 3.21)
# A consumer of an installed FullDecimal (the release archives, vcpkg): find_package, link, run.
project(fulldecimal_package_test LANGUAGES CXX)
set(CMAKE_CXX_STANDARD 20)
find_package(FullDecimal 0.1 CONFIG REQUIRED)
add_executable(package_test main.cpp)
target_link_libraries(package_test PRIVATE FullDecimal::FullDecimal)
