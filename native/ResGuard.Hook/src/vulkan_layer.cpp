// Explicit Vulkan layer: intercepts vkQueuePresentKHR and applies the same
// frame pacing as the DXGI/D3D9/OpenGL hooks, reading ResGuard shared memory.
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>

#include <windows.h>

#include <atomic>
#include <cstdint>
#include <cstring>

#include "ipc.h"
#include "shared_state.h"

namespace {

PFN_vkGetInstanceProcAddr g_nextGetInstanceProcAddr = nullptr;
PFN_vkGetDeviceProcAddr g_nextGetDeviceProcAddr = nullptr;
PFN_vkQueuePresentKHR g_nextQueuePresent = nullptr;
resguard::SharedMemory g_shared;
std::atomic<int64_t> g_nextDeadline{0};
int64_t g_frequency = 0;

VkLayerInstanceCreateInfo* GetInstanceChainInfo(const VkInstanceCreateInfo* createInfo, VkLayerFunction function) {
    auto* chainInfo = reinterpret_cast<const VkLayerInstanceCreateInfo*>(createInfo->pNext);
    while (chainInfo != nullptr &&
           !(chainInfo->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO &&
             chainInfo->function == function)) {
        chainInfo = reinterpret_cast<const VkLayerInstanceCreateInfo*>(chainInfo->pNext);
    }

    return const_cast<VkLayerInstanceCreateInfo*>(chainInfo);
}

VkLayerDeviceCreateInfo* GetDeviceChainInfo(const VkDeviceCreateInfo* createInfo, VkLayerFunction function) {
    auto* chainInfo = reinterpret_cast<const VkLayerDeviceCreateInfo*>(createInfo->pNext);
    while (chainInfo != nullptr &&
           !(chainInfo->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO &&
             chainInfo->function == function)) {
        chainInfo = reinterpret_cast<const VkLayerDeviceCreateInfo*>(chainInfo->pNext);
    }

    return const_cast<VkLayerDeviceCreateInfo*>(chainInfo);
}

void PaceFrame(resguard::SharedState* state) {
    if (state == nullptr) {
        return;
    }

    if (g_frequency == 0) {
        LARGE_INTEGER frequency{};
        QueryPerformanceFrequency(&frequency);
        g_frequency = frequency.QuadPart;
    }

    const uint32_t flags = static_cast<uint32_t>(InterlockedCompareExchange(
        reinterpret_cast<volatile LONG*>(&state->flags), 0, 0));
    const uint32_t target = static_cast<uint32_t>(InterlockedCompareExchange(
        reinterpret_cast<volatile LONG*>(&state->targetFps), 0, 0));

    if ((flags & resguard::kFlagLimiterEnabled) == 0 || target < 1 || target > 1000) {
        g_nextDeadline.store(0);
        return;
    }

    const int64_t frameTicks = g_frequency / target;
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    int64_t deadline = g_nextDeadline.load();
    if (deadline == 0) {
        deadline = now.QuadPart;
    }
    deadline += frameTicks;

    if (deadline > now.QuadPart) {
        const int64_t waitTicks = deadline - now.QuadPart;
        const int64_t waitMs = waitTicks * 1000 / g_frequency;
        if (waitMs > 1) {
            Sleep(static_cast<DWORD>(waitMs - 1));
        }

        while (true) {
            LARGE_INTEGER check{};
            QueryPerformanceCounter(&check);
            if (check.QuadPart >= deadline) {
                break;
            }
            YieldProcessor();
        }
    } else {
        deadline = now.QuadPart;
    }

    g_nextDeadline.store(deadline);
}

VKAPI_ATTR VkResult VKAPI_CALL LayerQueuePresent(VkQueue queue, const VkPresentInfoKHR* presentInfo) {
    if (g_shared.Get() == nullptr) {
        g_shared.Create(GetCurrentProcessId());
    }

    PaceFrame(g_shared.Get());
    return g_nextQueuePresent != nullptr
        ? g_nextQueuePresent(queue, presentInfo)
        : VK_ERROR_INITIALIZATION_FAILED;
}

VKAPI_ATTR VkResult VKAPI_CALL LayerCreateInstance(
    const VkInstanceCreateInfo* createInfo,
    const VkAllocationCallbacks* allocator,
    VkInstance* instance) {
    VkLayerInstanceCreateInfo* chainInfo = GetInstanceChainInfo(createInfo, VK_LAYER_LINK_INFO);
    if (chainInfo == nullptr || chainInfo->u.pLayerInfo == nullptr) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    g_nextGetInstanceProcAddr = chainInfo->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    auto nextCreateInstance = reinterpret_cast<PFN_vkCreateInstance>(
        g_nextGetInstanceProcAddr(nullptr, "vkCreateInstance"));
    chainInfo->u.pLayerInfo = chainInfo->u.pLayerInfo->pNext;
    return nextCreateInstance(createInfo, allocator, instance);
}

VKAPI_ATTR VkResult VKAPI_CALL LayerCreateDevice(
    VkPhysicalDevice physicalDevice,
    const VkDeviceCreateInfo* createInfo,
    const VkAllocationCallbacks* allocator,
    VkDevice* device) {
    VkLayerDeviceCreateInfo* chainInfo = GetDeviceChainInfo(createInfo, VK_LAYER_LINK_INFO);
    if (chainInfo == nullptr || chainInfo->u.pLayerInfo == nullptr) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    PFN_vkGetInstanceProcAddr nextGetInstanceProcAddr = chainInfo->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    g_nextGetDeviceProcAddr = chainInfo->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    auto nextCreateDevice = reinterpret_cast<PFN_vkCreateDevice>(
        nextGetInstanceProcAddr(nullptr, "vkCreateDevice"));
    chainInfo->u.pLayerInfo = chainInfo->u.pLayerInfo->pNext;

    VkResult result = nextCreateDevice(physicalDevice, createInfo, allocator, device);
    if (result == VK_SUCCESS) {
        g_nextQueuePresent = reinterpret_cast<PFN_vkQueuePresentKHR>(
            g_nextGetDeviceProcAddr(*device, "vkQueuePresentKHR"));
    }

    return result;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL LayerGetDeviceProcAddr(VkDevice device, const char* name);

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL LayerGetInstanceProcAddr(VkInstance instance, const char* name) {
    if (std::strcmp(name, "vkGetInstanceProcAddr") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerGetInstanceProcAddr);
    }
    if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerGetDeviceProcAddr);
    }
    if (std::strcmp(name, "vkCreateInstance") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerCreateInstance);
    }
    if (std::strcmp(name, "vkCreateDevice") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerCreateDevice);
    }
    if (std::strcmp(name, "vkQueuePresentKHR") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerQueuePresent);
    }

    return g_nextGetInstanceProcAddr != nullptr
        ? g_nextGetInstanceProcAddr(instance, name)
        : nullptr;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL LayerGetDeviceProcAddr(VkDevice device, const char* name) {
    if (std::strcmp(name, "vkGetDeviceProcAddr") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerGetDeviceProcAddr);
    }
    if (std::strcmp(name, "vkQueuePresentKHR") == 0) {
        return reinterpret_cast<PFN_vkVoidFunction>(LayerQueuePresent);
    }

    return g_nextGetDeviceProcAddr != nullptr
        ? g_nextGetDeviceProcAddr(device, name)
        : nullptr;
}

} // namespace

VKAPI_ATTR VkResult VKAPI_CALL
vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* version) {
    if (version == nullptr ||
        version->sType != LAYER_NEGOTIATE_INTERFACE_STRUCT ||
        version->loaderLayerInterfaceVersion < 2) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    version->loaderLayerInterfaceVersion = 2;
    version->pfnGetInstanceProcAddr = LayerGetInstanceProcAddr;
    version->pfnGetDeviceProcAddr = LayerGetDeviceProcAddr;
    version->pfnGetPhysicalDeviceProcAddr = nullptr;
    return VK_SUCCESS;
}

#pragma comment(linker, "/EXPORT:vkNegotiateLoaderLayerInterfaceVersion")

extern "C" __declspec(dllexport) VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL
vkGetInstanceProcAddr(VkInstance instance, const char* name) {
    return LayerGetInstanceProcAddr(instance, name);
}

extern "C" __declspec(dllexport) VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL
vkGetDeviceProcAddr(VkDevice device, const char* name) {
    return LayerGetDeviceProcAddr(device, name);
}
