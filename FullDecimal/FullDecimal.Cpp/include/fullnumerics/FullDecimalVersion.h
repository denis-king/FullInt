// The FullDecimal version at compile time, for code that needs a feature of a later version:
//   #if FULLDECIMAL_VERSION < FULLDECIMAL_MAKE_VERSION(0, 2, 0)  #error ...
// CMakeLists.txt checks that it agrees with project(FullDecimal VERSION ...).
#pragma once

#define FULLDECIMAL_VERSION_MAJOR 0
#define FULLDECIMAL_VERSION_MINOR 1
#define FULLDECIMAL_VERSION_PATCH 0
#define FULLDECIMAL_MAKE_VERSION(major, minor, patch) ((major) * 1000000 + (minor) * 1000 + (patch))
#define FULLDECIMAL_VERSION FULLDECIMAL_MAKE_VERSION(FULLDECIMAL_VERSION_MAJOR, FULLDECIMAL_VERSION_MINOR, FULLDECIMAL_VERSION_PATCH)
