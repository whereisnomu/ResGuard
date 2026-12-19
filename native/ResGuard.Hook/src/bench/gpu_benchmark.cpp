// D3D11 device-to-device copy benchmark exported for the managed calibrator.
#include <windows.h>

#include <d3d11.h>
#include <dxgi.h>

#include <cstdint>

namespace {

constexpr UINT kBufferSize = 128u * 1024u * 1024u;
constexpr int kCopyCount = 40;

struct GpuBenchmarkResult {
    uint32_t size;
    uint32_t vendorId;
    uint32_t deviceId;
    uint32_t reserved;
    uint64_t copyBandwidthBytesPerSecond;
    uint64_t dedicatedVideoMemoryBytes;
    uint64_t elapsedNanoseconds;
    uint64_t reserved2;
};

static_assert(sizeof(GpuBenchmarkResult) == 48, "must match GpuBenchmarkResultNative");

void WaitForQuery(ID3D11DeviceContext* context, ID3D11Query* query) {
    while (context->GetData(query, nullptr, 0, 0) == S_FALSE) {
        Sleep(0);
    }
}

} // namespace

extern "C" __declspec(dllexport) int __stdcall ResGuardMeasureGpuBandwidth(GpuBenchmarkResult* result) {
    if (result == nullptr || result->size != sizeof(GpuBenchmarkResult)) {
        return 1;
    }

    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    D3D_FEATURE_LEVEL featureLevel{};
    HRESULT status = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0,
        D3D11_SDK_VERSION, &device, &featureLevel, &context);
    if (FAILED(status)) {
        return 2;
    }

    IDXGIDevice* dxgiDevice = nullptr;
    IDXGIAdapter* adapter = nullptr;
    DXGI_ADAPTER_DESC adapterDesc{};
    if (SUCCEEDED(device->QueryInterface(__uuidof(IDXGIDevice), reinterpret_cast<void**>(&dxgiDevice)))) {
        if (SUCCEEDED(dxgiDevice->GetAdapter(&adapter))) {
            adapter->GetDesc(&adapterDesc);
            adapter->Release();
        }
        dxgiDevice->Release();
    }

    D3D11_BUFFER_DESC description{};
    description.ByteWidth = kBufferSize;
    description.Usage = D3D11_USAGE_DEFAULT;
    description.BindFlags = D3D11_BIND_UNORDERED_ACCESS;

    ID3D11Buffer* source = nullptr;
    ID3D11Buffer* destination = nullptr;
    ID3D11Query* query = nullptr;
    int exitCode = 0;

    if (FAILED(device->CreateBuffer(&description, nullptr, &source)) ||
        FAILED(device->CreateBuffer(&description, nullptr, &destination))) {
        exitCode = 3;
        goto cleanup;
    }

    {
        D3D11_QUERY_DESC queryDescription{};
        queryDescription.Query = D3D11_QUERY_EVENT;
        if (FAILED(device->CreateQuery(&queryDescription, &query))) {
            exitCode = 4;
            goto cleanup;
        }
    }

    // Warm up the copy path and wait for the GPU before timing.
    context->CopyResource(destination, source);
    context->End(query);
    WaitForQuery(context, query);

    {
        LARGE_INTEGER frequency{}, start{}, end{};
        QueryPerformanceFrequency(&frequency);
        QueryPerformanceCounter(&start);

        for (int index = 0; index < kCopyCount; index++) {
            if ((index % 2) == 0) {
                context->CopyResource(destination, source);
            } else {
                context->CopyResource(source, destination);
            }
        }

        context->End(query);
        WaitForQuery(context, query);
        QueryPerformanceCounter(&end);

        const double seconds = static_cast<double>(end.QuadPart - start.QuadPart) /
            static_cast<double>(frequency.QuadPart);
        if (seconds <= 0) {
            exitCode = 5;
            goto cleanup;
        }

        result->vendorId = adapterDesc.VendorId;
        result->deviceId = adapterDesc.DeviceId;
        result->dedicatedVideoMemoryBytes = adapterDesc.DedicatedVideoMemory;
        result->copyBandwidthBytesPerSecond = static_cast<uint64_t>(
            static_cast<double>(kBufferSize) * kCopyCount / seconds);
        result->elapsedNanoseconds = static_cast<uint64_t>(seconds * 1e9);
    }

cleanup:
    if (query != nullptr) {
        query->Release();
    }
    if (destination != nullptr) {
        destination->Release();
    }
    if (source != nullptr) {
        source->Release();
    }
    context->Release();
    device->Release();
    return exitCode;
}
