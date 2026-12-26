vcpkg_from_github(
    OUT_SOURCE_PATH SOURCE_PATH
    REPO denis-king/FullNumerics
    REF "fulldecimal-v${VERSION}"
    SHA512 @SHA512@
    HEAD_REF master
)

# a static library over FullInt's (plain C++: no assembly of its own)
vcpkg_check_linkage(ONLY_STATIC_LIBRARY)

vcpkg_cmake_configure(
    SOURCE_PATH "${SOURCE_PATH}/FullDecimal/FullDecimal.Cpp"
    OPTIONS
        -DFULLDECIMAL_FIND_FULLINT=ON
        -DFULLDECIMAL_INSTALL=ON
        -DFULLDECIMAL_BUILD_TESTS=OFF
)
vcpkg_cmake_install()
vcpkg_cmake_config_fixup(CONFIG_PATH lib/cmake/FullDecimal)

file(REMOVE_RECURSE
    "${CURRENT_PACKAGES_DIR}/debug/include"
    "${CURRENT_PACKAGES_DIR}/debug/share"
    "${CURRENT_PACKAGES_DIR}/share/doc")
file(INSTALL "${CMAKE_CURRENT_LIST_DIR}/usage" DESTINATION "${CURRENT_PACKAGES_DIR}/share/${PORT}")
vcpkg_install_copyright(FILE_LIST "${SOURCE_PATH}/LICENSE")
