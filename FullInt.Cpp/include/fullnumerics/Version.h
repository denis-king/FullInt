// The library version at compile time, for code that needs a feature of a later version:
//   #if FULLINT_VERSION < FULLINT_MAKE_VERSION(1, 1, 0)  #error ...
// CMakeLists.txt checks that it agrees with project(FullInt VERSION ...).
#pragma once

#define FULLINT_VERSION_MAJOR 1
#define FULLINT_VERSION_MINOR 0
#define FULLINT_VERSION_PATCH 0
#define FULLINT_MAKE_VERSION(major, minor, patch) ((major) * 1000000 + (minor) * 1000 + (patch))
#define FULLINT_VERSION FULLINT_MAKE_VERSION(FULLINT_VERSION_MAJOR, FULLINT_VERSION_MINOR, FULLINT_VERSION_PATCH)
