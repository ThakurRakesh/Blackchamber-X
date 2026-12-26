# Blackchamber-X native core: in-house C++17, no third-party code.
cmake_minimum_required(VERSION 3.16)
project(bcxcore VERSION 1.0.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

find_package(Threads REQUIRED)

add_library(bcxcore SHARED src/math.cpp src/text.cpp src/gguf.cpp src/llm.cpp)
target_include_directories(bcxcore PUBLIC include)
target_link_libraries(bcxcore PRIVATE Threads::Threads)
if(MSVC)
  target_compile_options(bcxcore PRIVATE /O2 /W3 /fp:fast)
else()
  target_compile_options(bcxcore PRIVATE -O3 -Wall -Wextra -ffp-contract=fast)
  option(BCX_NATIVE_ARCH "Tune for the build machine (not portable)" OFF)
  if(BCX_NATIVE_ARCH)
    target_compile_options(bcxcore PRIVATE -march=native)
  endif()
endif()

add_executable(bcxcore_selftest tests/selftest.cpp)
target_link_libraries(bcxcore_selftest PRIVATE bcxcore)
enable_testing()
add_test(NAME bcxcore_selftest COMMAND bcxcore_selftest)

add_executable(bcxrun tools/bcxrun.cpp)
target_link_libraries(bcxrun PRIVATE bcxcore)
