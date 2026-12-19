// Bounded D3D11/D3D9/OpenGL/Vulkan exercise used to verify the Present hooks and FPS cap.
#define VK_NO_PROTOTYPES
#include <windows.h>

#include <d3d11.h>
#include <d3d9.h>
#include <dxgi1_2.h>

#include <GL/gl.h>
#include <vulkan/vulkan.h>

#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

namespace {

HWND CreateHiddenWindow() {
    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = L"ResGuardHookTestWindow";
    RegisterClassExW(&windowClass);

    return CreateWindowExW(
        0, windowClass.lpszClassName, L"ResGuard hook test", WS_OVERLAPPEDWINDOW,
        0, 0, 320, 200, nullptr, nullptr, windowClass.hInstance, nullptr);
}

double SecondsSince(const LARGE_INTEGER& start, const LARGE_INTEGER& frequency) {
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    return static_cast<double>(now.QuadPart - start.QuadPart) /
        static_cast<double>(frequency.QuadPart);
}

void WriteReport(const char* reportPath, const char* api, unsigned long long frames, double total) {
    if (reportPath == nullptr) {
        return;
    }

    FILE* report = std::fopen(reportPath, "w");
    if (report != nullptr) {
        std::fprintf(report, "api=%s presents=%llu seconds=%.3f fps=%.1f\n", api, frames, total, frames / total);
        std::fclose(report);
    }
}

int RunD3D11(HWND window, int seconds) {
    DXGI_SWAP_CHAIN_DESC description{};
    description.BufferCount = 2;
    description.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.OutputWindow = window;
    description.SampleDesc.Count = 1;
    description.Windowed = TRUE;
    description.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    IDXGISwapChain* swapChain = nullptr;
    D3D_FEATURE_LEVEL featureLevel{};
    HRESULT result = D3D11CreateDeviceAndSwapChain(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION,
        &description, &swapChain, &device, &featureLevel, &context);
    if (FAILED(result)) {
        std::printf("d3d11 device failed 0x%08lX\n", result);
        return 1;
    }

    IDXGISwapChain1* swapChain1 = nullptr;
    swapChain->QueryInterface(__uuidof(IDXGISwapChain1), reinterpret_cast<void**>(&swapChain1));

    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        const double elapsed = SecondsSince(start, frequency);
        if (elapsed >= seconds) {
            break;
        }

        if (swapChain1 != nullptr && (frames % 2) == 0) {
            DXGI_PRESENT_PARAMETERS parameters{};
            swapChain1->Present1(0, 0, &parameters);
        } else {
            swapChain->Present(0, 0);
        }
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=d3d11 presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);

    if (swapChain1 != nullptr) {
        swapChain1->Release();
    }
    swapChain->Release();
    context->Release();
    device->Release();
    return 0;
}

int RunD3D9(HWND window, int seconds, int delaySeconds, const char* reportPath) {
    IDirect3D9* d3d = Direct3DCreate9(D3D_SDK_VERSION);
    if (d3d == nullptr) {
        std::printf("d3d9 creation failed\n");
        return 1;
    }

    D3DPRESENT_PARAMETERS parameters{};
    parameters.Windowed = TRUE;
    parameters.SwapEffect = D3DSWAPEFFECT_DISCARD;
    parameters.hDeviceWindow = window;
    parameters.BackBufferWidth = 320;
    parameters.BackBufferHeight = 200;
    parameters.BackBufferFormat = D3DFMT_X8R8G8B8;
    parameters.PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;

    IDirect3DDevice9* device = nullptr;
    HRESULT result = d3d->CreateDevice(
        D3DADAPTER_DEFAULT, D3DDEVTYPE_HAL, window,
        D3DCREATE_SOFTWARE_VERTEXPROCESSING, &parameters, &device);
    d3d->Release();
    if (FAILED(result) || device == nullptr) {
        std::printf("d3d9 device failed 0x%08lX\n", result);
        return 1;
    }

    void** deviceVtable = *reinterpret_cast<void***>(device);
    std::printf("api=d3d9 vtable=%p present=%p\n", static_cast<void*>(deviceVtable), deviceVtable[17]);

    if (delaySeconds > 0) {
        Sleep(static_cast<DWORD>(delaySeconds) * 1000);
    }

    using Present9Fn = HRESULT(WINAPI*)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        const double elapsed = SecondsSince(start, frequency);
        if (elapsed >= seconds) {
            break;
        }

        device->Clear(0, nullptr, D3DCLEAR_TARGET, D3DCOLOR_XRGB(0, 0, 0), 1.0f, 0);
        device->BeginScene();
        device->EndScene();

        // Reload the vtable entry every frame, like a real render loop, so an
        // installed hook cannot be bypassed by a cached function pointer.
        auto present = reinterpret_cast<Present9Fn>(InterlockedCompareExchangePointer(
            reinterpret_cast<void* volatile*>(&deviceVtable[17]), nullptr, nullptr));
        present(device, nullptr, nullptr, nullptr, nullptr);
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=d3d9 presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);
    WriteReport(reportPath, "d3d9", frames, total);

    device->Release();
    return 0;
}

int RunOpenGl(HWND window, int seconds, int delaySeconds, const char* reportPath) {
    HDC dc = GetDC(window);
    PIXELFORMATDESCRIPTOR descriptor{};
    descriptor.nSize = sizeof(descriptor);
    descriptor.nVersion = 1;
    descriptor.dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER;
    descriptor.iPixelType = PFD_TYPE_RGBA;
    descriptor.cColorBits = 32;

    int format = ChoosePixelFormat(dc, &descriptor);
    if (format == 0 || !SetPixelFormat(dc, format, &descriptor)) {
        std::printf("opengl pixel format failed\n");
        ReleaseDC(window, dc);
        return 1;
    }

    HGLRC context = wglCreateContext(dc);
    if (context == nullptr || !wglMakeCurrent(dc, context)) {
        std::printf("opengl context failed\n");
        if (context != nullptr) {
            wglDeleteContext(context);
        }
        ReleaseDC(window, dc);
        return 1;
    }

    HMODULE opengl = GetModuleHandleW(L"opengl32.dll");
    if (delaySeconds > 0) {
        Sleep(static_cast<DWORD>(delaySeconds) * 1000);
    }

    glClearColor(0.0f, 0.0f, 0.0f, 1.0f);
    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        if (SecondsSince(start, frequency) >= seconds) {
            break;
        }

        glClear(GL_COLOR_BUFFER_BIT);

        // Reload the export every frame so a cached pointer cannot bypass the hook.
        auto swap = reinterpret_cast<BOOL(WINAPI*)(HDC)>(GetProcAddress(opengl, "wglSwapBuffers"));
        swap(dc);
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=opengl presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);
    WriteReport(reportPath, "opengl", frames, total);

    wglMakeCurrent(nullptr, nullptr);
    wglDeleteContext(context);
    ReleaseDC(window, dc);
    return 0;
}

int RunVulkan(int seconds, int delaySeconds, const char* reportPath) {
    HMODULE vulkan = LoadLibraryW(L"vulkan-1.dll");
    if (vulkan == nullptr) {
        std::printf("vulkan loader not available\n");
        return 1;
    }

    auto createInstance = reinterpret_cast<PFN_vkCreateInstance>(GetProcAddress(vulkan, "vkCreateInstance"));
    auto getInstanceProcAddr = reinterpret_cast<PFN_vkGetInstanceProcAddr>(GetProcAddress(vulkan, "vkGetInstanceProcAddr"));
    if (createInstance == nullptr || getInstanceProcAddr == nullptr) {
        std::printf("vulkan exports missing\n");
        return 1;
    }

    VkApplicationInfo application{VK_STRUCTURE_TYPE_APPLICATION_INFO};
    application.pApplicationName = "ResGuard hook test";
    application.applicationVersion = VK_MAKE_VERSION(1, 0, 0);
    application.pEngineName = "ResGuard";
    application.engineVersion = VK_MAKE_VERSION(1, 0, 0);
    application.apiVersion = VK_API_VERSION_1_0;

    VkInstanceCreateInfo instanceInfo{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
    instanceInfo.pApplicationInfo = &application;

    VkInstance instance = VK_NULL_HANDLE;
    if (createInstance(&instanceInfo, nullptr, &instance) != VK_SUCCESS) {
        std::printf("vulkan instance failed\n");
        return 1;
    }

    auto enumeratePhysicalDevices = reinterpret_cast<PFN_vkEnumeratePhysicalDevices>(
        getInstanceProcAddr(instance, "vkEnumeratePhysicalDevices"));
    auto getQueueFamilyProperties = reinterpret_cast<PFN_vkGetPhysicalDeviceQueueFamilyProperties>(
        getInstanceProcAddr(instance, "vkGetPhysicalDeviceQueueFamilyProperties"));
    auto createDevice = reinterpret_cast<PFN_vkCreateDevice>(
        getInstanceProcAddr(instance, "vkCreateDevice"));
    auto getDeviceQueue = reinterpret_cast<PFN_vkGetDeviceQueue>(
        getInstanceProcAddr(instance, "vkGetDeviceQueue"));
    auto destroyDevice = reinterpret_cast<PFN_vkDestroyDevice>(
        getInstanceProcAddr(instance, "vkDestroyDevice"));
    auto destroyInstance = reinterpret_cast<PFN_vkDestroyInstance>(
        getInstanceProcAddr(instance, "vkDestroyInstance"));

    if (enumeratePhysicalDevices == nullptr || getQueueFamilyProperties == nullptr ||
        createDevice == nullptr || getDeviceQueue == nullptr ||
        destroyDevice == nullptr || destroyInstance == nullptr) {
        std::printf("vulkan instance functions missing\n");
        return 1;
    }

    uint32_t deviceCount = 0;
    enumeratePhysicalDevices(instance, &deviceCount, nullptr);
    if (deviceCount == 0) {
        std::printf("no vulkan physical devices\n");
        return 1;
    }

    std::vector<VkPhysicalDevice> devices(deviceCount);
    enumeratePhysicalDevices(instance, &deviceCount, devices.data());

    uint32_t familyCount = 0;
    getQueueFamilyProperties(devices[0], &familyCount, nullptr);
    std::vector<VkQueueFamilyProperties> families(familyCount);
    getQueueFamilyProperties(devices[0], &familyCount, families.data());

    uint32_t graphicsFamily = UINT32_MAX;
    for (uint32_t index = 0; index < familyCount; index++) {
        if ((families[index].queueFlags & VK_QUEUE_GRAPHICS_BIT) != 0) {
            graphicsFamily = index;
            break;
        }
    }

    if (graphicsFamily == UINT32_MAX) {
        std::printf("no graphics queue family\n");
        return 1;
    }

    const float priority = 1.0f;
    VkDeviceQueueCreateInfo queueInfo{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
    queueInfo.queueFamilyIndex = graphicsFamily;
    queueInfo.queueCount = 1;
    queueInfo.pQueuePriorities = &priority;

    VkDeviceCreateInfo deviceInfo{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO};
    deviceInfo.queueCreateInfoCount = 1;
    deviceInfo.pQueueCreateInfos = &queueInfo;

    VkDevice device = VK_NULL_HANDLE;
    if (createDevice(devices[0], &deviceInfo, nullptr, &device) != VK_SUCCESS) {
        std::printf("vulkan device failed\n");
        return 1;
    }

    VkQueue queue = VK_NULL_HANDLE;
    getDeviceQueue(device, graphicsFamily, 0, &queue);

    if (delaySeconds > 0) {
        Sleep(static_cast<DWORD>(delaySeconds) * 1000);
    }

    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    VkPresentInfoKHR presentInfo{VK_STRUCTURE_TYPE_PRESENT_INFO_KHR};
    unsigned long long frames = 0;
    while (SecondsSince(start, frequency) < seconds) {
        // Reload the loader export every frame, like a normal render loop.
        auto present = reinterpret_cast<PFN_vkQueuePresentKHR>(GetProcAddress(vulkan, "vkQueuePresentKHR"));
        present(queue, &presentInfo);
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=vulkan presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);
    WriteReport(reportPath, "vulkan", frames, total);

    destroyDevice(device, nullptr);
    destroyInstance(instance, nullptr);
    return 0;
}

int RunVulkanProbe(int seconds) {
    HMODULE vulkan = LoadLibraryW(L"vulkan-1.dll");
    if (vulkan == nullptr) {
        std::printf("vulkan probe: loader not available\n");
        return 1;
    }

    std::printf("api=vulkan-probe loader=%p seconds=%d\n", static_cast<void*>(vulkan), seconds);
    Sleep(static_cast<DWORD>(seconds) * 1000);
    return 0;
}

} // namespace

int main(int argc, char** argv) {
    int seconds = 4;
    int delaySeconds = 0;
    std::string api = "d3d11";
    const char* reportPath = nullptr;
    for (int i = 1; i < argc; i++) {
        std::string argument = argv[i];
        if (argument == "--seconds" && i + 1 < argc) {
            seconds = std::atoi(argv[++i]);
        } else if (argument == "--delay" && i + 1 < argc) {
            delaySeconds = std::atoi(argv[++i]);
        } else if (argument == "--api" && i + 1 < argc) {
            api = argv[++i];
        } else if (argument == "--report" && i + 1 < argc) {
            reportPath = argv[++i];
        }
    }

    HWND window = CreateHiddenWindow();
    if (window == nullptr) {
        std::printf("window failed %lu\n", GetLastError());
        return 1;
    }

    const int result = api == "d3d9"
        ? RunD3D9(window, seconds, delaySeconds, reportPath)
        : api == "opengl"
            ? RunOpenGl(window, seconds, delaySeconds, reportPath)
            : api == "vulkan-probe"
                ? RunVulkanProbe(seconds)
                : api == "vulkan"
                    ? RunVulkan(seconds, delaySeconds, reportPath)
                    : RunD3D11(window, seconds);
    DestroyWindow(window);
    return result;
}
