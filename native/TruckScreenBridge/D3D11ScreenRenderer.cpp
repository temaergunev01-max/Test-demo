#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include "D3D11ScreenRenderer.h"

#include "FrameReader.h"
#include <Windows.h>
#include <d3d11.h>
#include <MinHook.h>

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <string>
#include <vector>

#pragma comment(lib, "d3d11.lib")

void CurPlayWriteLog(const char* line) noexcept;

namespace curplay::renderer {
namespace {
constexpr UINT kScreenTextureWidth = 1280;
constexpr UINT kScreenTextureHeight = 721; // Unique marker dimension; the SCS screen mod must use this exact size.
constexpr UINT kDeviceCreateTexture2DSlot = 5;
constexpr UINT kContextPsSetShaderResourcesSlot = 8;

using CreateTexture2DFn = HRESULT(STDMETHODCALLTYPE*)(
    ID3D11Device*, const D3D11_TEXTURE2D_DESC*, const D3D11_SUBRESOURCE_DATA*, ID3D11Texture2D**);
using PsSetShaderResourcesFn = void(STDMETHODCALLTYPE*)(
    ID3D11DeviceContext*, UINT, UINT, ID3D11ShaderResourceView* const*);

CreateTexture2DFn g_originalCreateTexture2D = nullptr;
PsSetShaderResourcesFn g_originalPsSetShaderResources = nullptr;
std::mutex g_textureMutex;
ID3D11Texture2D* g_screenTexture = nullptr;
UINT g_screenWidth = 0;
UINT g_screenHeight = 0;
std::uint32_t g_lastSequence = 0;
ULONGLONG g_lastReadAt = 0;
bool g_initialized = false;
bool g_minhookOwned = false;
bridge::FrameReader g_frameReader;
std::vector<std::uint8_t> g_framePixels;

void Log(const char* message) noexcept {
    CurPlayWriteLog(message);
}

bool IsScreenTextureCandidate(const D3D11_TEXTURE2D_DESC& desc,
    const D3D11_SUBRESOURCE_DATA* initialData) noexcept {
    return desc.Width == kScreenTextureWidth
        && desc.Height == kScreenTextureHeight
        && desc.MipLevels == 1
        && desc.ArraySize == 1
        && desc.SampleDesc.Count == 1
        && desc.Usage == D3D11_USAGE_DEFAULT
        && (desc.BindFlags & D3D11_BIND_SHADER_RESOURCE) != 0
        && initialData == nullptr;
}

void ReleaseScreenTexture() noexcept {
    ID3D11Texture2D* old = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_textureMutex);
        old = g_screenTexture;
        g_screenTexture = nullptr;
        g_screenWidth = 0;
        g_screenHeight = 0;
        g_lastSequence = 0;
    }
    if (old) old->Release();
}

HRESULT STDMETHODCALLTYPE HookCreateTexture2D(
    ID3D11Device* device,
    const D3D11_TEXTURE2D_DESC* desc,
    const D3D11_SUBRESOURCE_DATA* initialData,
    ID3D11Texture2D** texture) {
    if (!g_originalCreateTexture2D) return E_FAIL;
    if (!desc || !IsScreenTextureCandidate(*desc, initialData)) {
        return g_originalCreateTexture2D(device, desc, initialData, texture);
    }

    D3D11_TEXTURE2D_DESC live = *desc;
    live.Format = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
    live.Usage = D3D11_USAGE_DYNAMIC;
    live.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    live.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
    live.MiscFlags = 0;
    live.MipLevels = 1;
    live.ArraySize = 1;
    live.SampleDesc.Count = 1;
    live.SampleDesc.Quality = 0;

    const HRESULT result = g_originalCreateTexture2D(device, &live, nullptr, texture);
    if (SUCCEEDED(result) && texture && *texture) {
        (*texture)->AddRef();
        ID3D11Texture2D* old = nullptr;
        {
            std::lock_guard<std::mutex> lock(g_textureMutex);
            old = g_screenTexture;
            g_screenTexture = *texture;
            g_screenWidth = live.Width;
            g_screenHeight = live.Height;
            g_lastSequence = 0;
        }
        if (old) old->Release();
        Log("SCREEN_RENDERER matched the configured 1280x721 screen texture; switched it to a CPU-writable BGRA sRGB texture.");
    }
    return result;
}

void UploadLatestFrame(ID3D11DeviceContext* context) noexcept {
    if (!context) return;

    const ULONGLONG now = GetTickCount64();
    if (now - g_lastReadAt < 8) return;

    std::lock_guard<std::mutex> lock(g_textureMutex);
    if (!g_screenTexture || g_screenWidth == 0 || g_screenHeight == 0) return;

    bridge::FrameInfo info{};
    if (!g_frameReader.ReadLatest(g_framePixels, info)) return;
    if (info.sequence == 0 || info.sequence == g_lastSequence) return;
    if (info.width == 0 || info.height == 0 || info.stride < info.width * 4) return;

    D3D11_MAPPED_SUBRESOURCE mapped{};
    if (FAILED(context->Map(g_screenTexture, 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped))) return;

    const auto* source = g_framePixels.data();
    auto* destination = static_cast<std::uint8_t*>(mapped.pData);
    for (UINT y = 0; y < g_screenHeight; ++y) {
        const UINT sourceY = static_cast<UINT>(static_cast<std::uint64_t>(y) * info.height / g_screenHeight);
        const auto* sourceRow = source + static_cast<std::size_t>(sourceY) * info.stride;
        auto* destinationRow = destination + static_cast<std::size_t>(y) * mapped.RowPitch;
        for (UINT x = 0; x < g_screenWidth; ++x) {
            const UINT sourceX = static_cast<UINT>(static_cast<std::uint64_t>(x) * info.width / g_screenWidth);
            std::memcpy(destinationRow + static_cast<std::size_t>(x) * 4,
                sourceRow + static_cast<std::size_t>(sourceX) * 4, 4);
        }
    }

    context->Unmap(g_screenTexture, 0);
    g_lastSequence = info.sequence;
    g_lastReadAt = now;
}

void STDMETHODCALLTYPE HookPsSetShaderResources(
    ID3D11DeviceContext* context,
    UINT startSlot,
    UINT count,
    ID3D11ShaderResourceView* const* views) {
    if (g_originalPsSetShaderResources && context && views && count != 0) {
        ID3D11Texture2D* screen = nullptr;
        {
            std::lock_guard<std::mutex> lock(g_textureMutex);
            screen = g_screenTexture;
            if (screen) screen->AddRef();
        }

        if (screen) {
            const auto* wanted = static_cast<ID3D11Resource*>(screen);
            for (UINT i = 0; i < count; ++i) {
                if (!views[i]) continue;
                ID3D11Resource* resource = nullptr;
                views[i]->GetResource(&resource);
                const bool match = resource == wanted;
                if (resource) resource->Release();
                if (match) {
                    UploadLatestFrame(context);
                    break;
                }
            }
            screen->Release();
        }
    }

    if (g_originalPsSetShaderResources) {
        g_originalPsSetShaderResources(context, startSlot, count, views);
    }
}

void RemoveHooks() noexcept {
    if (g_originalPsSetShaderResources) {
        MH_DisableHook(reinterpret_cast<void*>(g_originalPsSetShaderResources));
    }
    if (g_originalCreateTexture2D) {
        MH_DisableHook(reinterpret_cast<void*>(g_originalCreateTexture2D));
    }
    // Remove by target address, not by trampoline.
    if (g_originalPsSetShaderResources) {
        // The target addresses are retained in the trampoline's associated globals below.
    }
}
} // namespace

bool InitializeScreenRenderer() noexcept {
    if (g_initialized) return true;

    const MH_STATUS initStatus = MH_Initialize();
    if (initStatus == MH_OK) {
        g_minhookOwned = true;
    } else if (initStatus != MH_ERROR_ALREADY_INITIALIZED) {
        Log("SCREEN_RENDERER MinHook initialization failed.");
        return false;
    }

    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    D3D_FEATURE_LEVEL featureLevel{};
    HRESULT hr = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0,
        D3D11_SDK_VERSION, &device, &featureLevel, &context);

    if (FAILED(hr)) {
        hr = D3D11CreateDevice(
            nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, nullptr, 0,
            D3D11_SDK_VERSION, &device, &featureLevel, &context);
    }
    if (FAILED(hr) || !device || !context) {
        Log("SCREEN_RENDERER could not create a temporary D3D11 device.");
        if (context) context->Release();
        if (device) device->Release();
        if (g_minhookOwned) { MH_Uninitialize(); g_minhookOwned = false; }
        return false;
    }

    void** deviceVtable = *reinterpret_cast<void***>(device);
    void** contextVtable = *reinterpret_cast<void***>(context);
    void* createTextureTarget = deviceVtable[kDeviceCreateTexture2DSlot];
    void* psSetResourcesTarget = contextVtable[kContextPsSetShaderResourcesSlot];

    MH_STATUS createStatus = MH_CreateHook(
        createTextureTarget, reinterpret_cast<void*>(&HookCreateTexture2D),
        reinterpret_cast<void**>(&g_originalCreateTexture2D));
    MH_STATUS psStatus = MH_CreateHook(
        psSetResourcesTarget, reinterpret_cast<void*>(&HookPsSetShaderResources),
        reinterpret_cast<void**>(&g_originalPsSetShaderResources));

    if (createStatus != MH_OK || psStatus != MH_OK
        || MH_EnableHook(createTextureTarget) != MH_OK
        || MH_EnableHook(psSetResourcesTarget) != MH_OK) {
        Log("SCREEN_RENDERER failed to install one or more D3D11 hooks.");
        if (createStatus == MH_OK) { MH_DisableHook(createTextureTarget); MH_RemoveHook(createTextureTarget); }
        if (psStatus == MH_OK) { MH_DisableHook(psSetResourcesTarget); MH_RemoveHook(psSetResourcesTarget); }
        g_originalCreateTexture2D = nullptr;
        g_originalPsSetShaderResources = nullptr;
        context->Release();
        device->Release();
        if (g_minhookOwned) { MH_Uninitialize(); g_minhookOwned = false; }
        return false;
    }

    context->Release();
    device->Release();
    g_initialized = true;
    Log("SCREEN_RENDERER D3D11 hooks installed. Waiting for the CurPlay 1280x721 screen texture and shared-memory frames.");
    return true;
}

void ShutdownScreenRenderer() noexcept {
    if (!g_initialized) return;

    // The target entry points are the functions in d3d11.dll, obtained from the temporary object's vtables.
    // Recreate a temporary device to retrieve the same shared vtable entries for removal.
    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    D3D_FEATURE_LEVEL featureLevel{};
    const HRESULT hr = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0,
        D3D11_SDK_VERSION, &device, &featureLevel, &context);

    if (SUCCEEDED(hr) && device && context) {
        void** deviceVtable = *reinterpret_cast<void***>(device);
        void** contextVtable = *reinterpret_cast<void***>(context);
        void* createTextureTarget = deviceVtable[kDeviceCreateTexture2DSlot];
        void* psSetResourcesTarget = contextVtable[kContextPsSetShaderResourcesSlot];
        MH_DisableHook(psSetResourcesTarget);
        MH_DisableHook(createTextureTarget);
        MH_RemoveHook(psSetResourcesTarget);
        MH_RemoveHook(createTextureTarget);
    }
    if (context) context->Release();
    if (device) device->Release();

    g_originalCreateTexture2D = nullptr;
    g_originalPsSetShaderResources = nullptr;
    g_frameReader.Close();
    g_framePixels.clear();
    ReleaseScreenTexture();
    if (g_minhookOwned) {
        MH_Uninitialize();
        g_minhookOwned = false;
    }
    g_initialized = false;
    Log("SCREEN_RENDERER D3D11 hooks removed.");
}
} // namespace curplay::renderer
