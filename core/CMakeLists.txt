cmake_minimum_required(VERSION 3.16)
project(wow_wireless_core C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)

add_library(wow_wireless_core STATIC wow_wireless_core.c)
target_include_directories(wow_wireless_core PUBLIC include)

enable_testing()
add_executable(core_tests tests/core_tests.c)
target_link_libraries(core_tests PRIVATE wow_wireless_core)
add_test(NAME core_tests COMMAND core_tests)
