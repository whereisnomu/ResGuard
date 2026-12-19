cmake_minimum_required(VERSION 3.20)
project(ResGuard.Hook LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_library(ResGuard.Hook SHARED
    src/dllmain.cpp
    src/ipc.cpp
    src/overlay.cpp
    src/present_hook.cpp
)

target_include_directories(ResGuard.Hook PRIVATE src)
target_compile_definitions(ResGuard.Hook PRIVATE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    _WIN32_WINNT=0x0A00
    UNICODE
    _UNICODE
)
target_link_libraries(ResGuard.Hook PRIVATE d3d11 d3d9 dxgi winmm)

if(MSVC)
    target_compile_options(ResGuard.Hook PRIVATE /W4 /permissive- /EHsc)
endif()

set_target_properties(ResGuard.Hook PROPERTIES
    OUTPUT_NAME "ResGuard.Hook"
    PREFIX ""
)

add_library(ResGuard.VulkanLayer SHARED
    src/vulkan_layer.cpp
    src/ipc.cpp
)
target_include_directories(ResGuard.VulkanLayer PRIVATE src vendor/vulkan/include)
target_compile_definitions(ResGuard.VulkanLayer PRIVATE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    _WIN32_WINNT=0x0A00
    UNICODE
    _UNICODE
    VK_NO_PROTOTYPES
)
if(MSVC)
    target_compile_options(ResGuard.VulkanLayer PRIVATE /W4 /permissive- /EHsc)
endif()
set_target_properties(ResGuard.VulkanLayer PROPERTIES
    OUTPUT_NAME "ResGuard.VulkanLayer"
    PREFIX ""
)

add_library(ResGuard.Bench SHARED src/bench/gpu_benchmark.cpp)
target_compile_definitions(ResGuard.Bench PRIVATE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    _WIN32_WINNT=0x0A00
    UNICODE
    _UNICODE
)
target_link_libraries(ResGuard.Bench PRIVATE d3d11 dxgi)
if(MSVC)
    target_compile_options(ResGuard.Bench PRIVATE /W4 /permissive- /EHsc)
endif()
set_target_properties(ResGuard.Bench PROPERTIES
    OUTPUT_NAME "ResGuard.Bench"
    PREFIX ""
)

add_executable(ResGuard.HookTest tests/hook_test.cpp)
target_compile_definitions(ResGuard.HookTest PRIVATE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    _WIN32_WINNT=0x0A00
    UNICODE
    _UNICODE
)
target_link_libraries(ResGuard.HookTest PRIVATE d3d11 d3d9 dxgi opengl32 gdi32)
target_include_directories(ResGuard.HookTest PRIVATE vendor/vulkan/include)

if(MSVC)
    target_compile_options(ResGuard.HookTest PRIVATE /W4 /permissive- /EHsc)
endif()
