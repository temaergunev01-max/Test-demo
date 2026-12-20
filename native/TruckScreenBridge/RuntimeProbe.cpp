#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <Psapi.h>
#include <scssdk_telemetry.h>
#include <scssdk_telemetry_event.h>
#include <cstdint>
#include <cstring>
#include <string_view>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <sstream>
#include <string>
#include <algorithm>
#include <vector>
#include <utility>
#include "D3D11ScreenRenderer.h"

#pragma comment(lib, "Psapi.lib")

namespace {
constexpr ULONGLONG kProbeTimeoutMs = 90000;
ULONGLONG g_startedAt = 0;
ULONGLONG g_lastCheckAt = 0;
bool g_finished = false;
std::filesystem::path g_logPath;

std::filesystem::path GetLogPath() {
    wchar_t profile[MAX_PATH]{};
    const DWORD length = GetEnvironmentVariableW(L"USERPROFILE", profile, MAX_PATH);
    std::filesystem::path root = length > 0 && length < MAX_PATH
        ? std::filesystem::path(profile) / L"Documents" / L"Euro Truck Simulator 2"
        : std::filesystem::temp_directory_path();
    std::error_code ec;
    std::filesystem::create_directories(root, ec);
    return root / L"CurPlayScreenBridge.log";
}

void WriteLine(const std::string& line) noexcept {
    try {
        if (g_logPath.empty()) g_logPath = GetLogPath();
        std::ofstream file(g_logPath, std::ios::binary | std::ios::app);
        if (!file) return;
        file << line << "\r\n";
    } catch (...) {
    }
}

std::string Hex(std::uintptr_t value) {
    std::ostringstream out;
    out << "0x" << std::hex << std::uppercase << value;
    return out.str();
}

std::uint64_t HashBytes(const std::uint8_t* data, std::size_t size) noexcept {
    // FNV-1a is used as a compact section fingerprint, not as a security hash.
    std::uint64_t hash = 14695981039346656037ull;
    for (std::size_t i = 0; i < size; ++i) {
        hash ^= data[i];
        hash *= 1099511628211ull;
    }
    return hash;
}

void DescribeModule(const wchar_t* moduleName, const char* label) {
    HMODULE module = GetModuleHandleW(moduleName);
    if (!module) {
        WriteLine(std::string("MODULE ") + label + " not-loaded");
        return;
    }

    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(module);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) {
        WriteLine(std::string("MODULE ") + label + " invalid-dos-header");
        return;
    }
    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(
        reinterpret_cast<const std::uint8_t*>(module) + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) {
        WriteLine(std::string("MODULE ") + label + " invalid-nt-header");
        return;
    }

    std::ostringstream line;
    line << "MODULE " << label
         << " base=" << Hex(reinterpret_cast<std::uintptr_t>(module))
         << " imageSize=" << nt->OptionalHeader.SizeOfImage
         << " timestamp=" << nt->FileHeader.TimeDateStamp
         << " sections=" << nt->FileHeader.NumberOfSections;
    WriteLine(line.str());

    const IMAGE_SECTION_HEADER* section = IMAGE_FIRST_SECTION(nt);
    for (unsigned i = 0; i < nt->FileHeader.NumberOfSections; ++i) {
        char name[9]{};
        memcpy(name, section[i].Name, 8);
        std::ostringstream sectionLine;
        sectionLine << "SECTION " << label << " " << name
                    << " rva=" << Hex(section[i].VirtualAddress)
                    << " virtualSize=" << section[i].Misc.VirtualSize
                    << " rawSize=" << section[i].SizeOfRawData
                    << " characteristics=" << Hex(section[i].Characteristics);
        if (std::string_view(name) == ".text") {
            const auto* bytes = reinterpret_cast<const std::uint8_t*>(module)
                + section[i].VirtualAddress;
            const auto length = static_cast<std::size_t>(
                section[i].Misc.VirtualSize ? section[i].Misc.VirtualSize : section[i].SizeOfRawData);
            sectionLine << " fnv1a64=" << Hex(HashBytes(bytes, length));
        }
        WriteLine(sectionLine.str());
    }
}

void DescribeExport(const wchar_t* moduleName, const char* moduleLabel, const char* exportName) {
    HMODULE module = GetModuleHandleW(moduleName);
    if (!module) return;
    const auto address = reinterpret_cast<std::uintptr_t>(GetProcAddress(module, exportName));
    WriteLine(std::string("EXPORT ") + moduleLabel + "!" + exportName + "=" + Hex(address));
}


void ScanForScreenAssetReferences(HMODULE module) {
    if (!module) return;
    const auto* base = reinterpret_cast<const std::uint8_t*>(module);
    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || dos->e_lfanew <= 0) {
        WriteLine("SCREEN_SCAN invalid-dos-header");
        return;
    }
    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE || nt->OptionalHeader.SizeOfImage == 0) {
        WriteLine("SCREEN_SCAN invalid-nt-header");
        return;
    }

    const IMAGE_SECTION_HEADER* sections = IMAGE_FIRST_SECTION(nt);
    const IMAGE_SECTION_HEADER* textSection = nullptr;
    std::vector<std::pair<std::string, std::uintptr_t>> strings;
    const std::string_view needles[] = {
        "/vehicle/truck/share/gps.tobj",
        "/vehicle/truck/share/dashboard.tobj",
        "/ui/gps.sii",
        "/ui/dashboard.sii",
        "gps.tobj",
        "dashboard.tobj",
        "gps.sii",
        "dashboard.sii"
    };

    WriteLine("SCREEN_SCAN begin executable image for known stock-screen asset names");
    for (unsigned s = 0; s < nt->FileHeader.NumberOfSections; ++s) {
        char sectionName[9]{};
        std::memcpy(sectionName, sections[s].Name, 8);
        if (std::string_view(sectionName) == ".text") textSection = &sections[s];

        const std::size_t rva = sections[s].VirtualAddress;
        if (rva >= nt->OptionalHeader.SizeOfImage) continue;
        const std::size_t available = nt->OptionalHeader.SizeOfImage - rva;
        const std::size_t sectionSize = std::min<std::size_t>(
            sections[s].Misc.VirtualSize ? sections[s].Misc.VirtualSize : sections[s].SizeOfRawData,
            available);
        if (sectionSize == 0) continue;

        const auto* bytes = base + rva;
        for (const auto needle : needles) {
            if (needle.size() + 1 > sectionSize) continue;
            for (std::size_t offset = 0; offset + needle.size() < sectionSize; ++offset) {
                if (std::memcmp(bytes + offset, needle.data(), needle.size()) == 0
                    && bytes[offset + needle.size()] == 0) {
                    const auto address = reinterpret_cast<std::uintptr_t>(bytes + offset);
                    strings.emplace_back(std::string(needle), address);
                    std::ostringstream line;
                    line << "SCREEN_ASSET_STRING name=" << needle
                         << " section=" << sectionName
                         << " rva=" << Hex(rva + offset)
                         << " va=" << Hex(address);
                    WriteLine(line.str());
                }
            }
        }
    }

    if (strings.empty()) {
        WriteLine("SCREEN_SCAN no known stock-screen asset strings found in executable image");
        return;
    }
    if (!textSection) {
        WriteLine("SCREEN_SCAN executable has no .text section");
        return;
    }

    const std::size_t textRva = textSection->VirtualAddress;
    if (textRva >= nt->OptionalHeader.SizeOfImage) return;
    const std::size_t textSize = std::min<std::size_t>(
        textSection->Misc.VirtualSize ? textSection->Misc.VirtualSize : textSection->SizeOfRawData,
        nt->OptionalHeader.SizeOfImage - textRva);
    const auto* code = base + textRva;
    unsigned xrefCount = 0;

#if defined(_WIN64)
    // Find x64 RIP-relative LEA instructions that directly reference the asset strings.
    // This is read-only discovery; candidates are logged, never patched or executed.
    for (std::size_t offset = 0; offset + 7 <= textSize; ++offset) {
        const std::uint8_t rex = code[offset];
        if ((rex != 0x48 && rex != 0x4C) || code[offset + 1] != 0x8D
            || (code[offset + 2] & 0xC7) != 0x05) continue;

        std::int32_t displacement = 0;
        std::memcpy(&displacement, code + offset + 3, sizeof(displacement));
        const auto instructionEnd = reinterpret_cast<std::uintptr_t>(code + offset + 7);
        const auto target = static_cast<std::uintptr_t>(
            static_cast<std::intptr_t>(instructionEnd) + displacement);

        for (const auto& item : strings) {
            if (target != item.second) continue;
            const std::size_t begin = offset > 48 ? offset - 48 : 0;
            const std::size_t end = std::min<std::size_t>(textSize, offset + 64);
            std::ostringstream line;
            line << "SCREEN_ASSET_XREF name=" << item.first
                 << " instructionRva=" << Hex(textRva + offset)
                 << " targetRva=" << Hex(target - reinterpret_cast<std::uintptr_t>(base))
                 << " bytes=";
            for (std::size_t i = begin; i < end; ++i) {
                line << std::hex << std::uppercase << std::setw(2) << std::setfill('0')
                     << static_cast<unsigned>(code[i]);
            }
            WriteLine(line.str());
            ++xrefCount;
        }
    }
#else
    WriteLine("SCREEN_SCAN x86 executable: direct RIP-relative xref scan not applicable");
#endif

    std::ostringstream summary;
    summary << "SCREEN_SCAN complete strings=" << strings.size()
            << " directCodeReferences=" << xrefCount
            << " mode=read-only";
    WriteLine(summary.str());
}

void CaptureRuntimeInventory() {
    wchar_t exePath[MAX_PATH]{};
    GetModuleFileNameW(nullptr, exePath, MAX_PATH);
    WriteLine("=== CurPlay ETS2 runtime graphics inventory ===");
    WriteLine(std::string("PROCESS ") + std::filesystem::path(exePath).string());
    DescribeModule(nullptr, "eurotrucks2.exe");
    DescribeModule(L"d3d11.dll", "d3d11.dll");
    DescribeModule(L"dxgi.dll", "dxgi.dll");
    DescribeModule(L"prism3d.dll", "prism3d.dll");
    ScanForScreenAssetReferences(GetModuleHandleW(nullptr));
    DescribeExport(L"d3d11.dll", "d3d11.dll", "D3D11CreateDevice");
    DescribeExport(L"d3d11.dll", "d3d11.dll", "D3D11CreateDeviceAndSwapChain");
    DescribeExport(L"dxgi.dll", "dxgi.dll", "CreateDXGIFactory");
    DescribeExport(L"dxgi.dll", "dxgi.dll", "CreateDXGIFactory1");
    DescribeExport(L"dxgi.dll", "dxgi.dll", "CreateDXGIFactory2");
    WriteLine("=== Inventory complete; no game code was patched ===");
}

SCSAPI_VOID OnFrameStart(const scs_event_t, const void*, scs_context_t) {
    if (g_finished) return;
    const ULONGLONG now = GetTickCount64();
    if (g_startedAt == 0) {
        g_startedAt = now;
        g_logPath = GetLogPath();
        WriteLine("CurPlayScreenBridge loaded; waiting for ETS2 graphics modules.");
    }
    if (now - g_lastCheckAt < 1000) return;
    g_lastCheckAt = now;

    if (GetModuleHandleW(L"d3d11.dll") && GetModuleHandleW(L"dxgi.dll")) {
        CaptureRuntimeInventory();
        if (curplay::renderer::InitializeScreenRenderer()) {
            WriteLine("SCREEN_RENDERER initialized; awaiting the 1280x721 CurPlay screen texture.");
        } else {
            WriteLine("SCREEN_RENDERER initialization failed; no screen texture hook is active.");
        }
        g_finished = true;
        return;
    }
    if (now - g_startedAt >= kProbeTimeoutMs) {
        WriteLine("Graphics module wait timed out after 90 seconds.");
        DescribeModule(nullptr, "eurotrucks2.exe");
        DescribeModule(L"d3d11.dll", "d3d11.dll");
        DescribeModule(L"dxgi.dll", "dxgi.dll");
        g_finished = true;
    }
}
} // namespace

void CurPlayWriteLog(const char* line) noexcept {
    if (!line) return;
    try { WriteLine(line); } catch (...) {}
}

SCSAPI_RESULT scs_telemetry_init(const scs_u32_t version,
    const scs_telemetry_init_params_t* const params) {
    if (version != SCS_TELEMETRY_VERSION_1_00 && version != SCS_TELEMETRY_VERSION_1_01)
        return SCS_RESULT_unsupported;
    if (!params) return SCS_RESULT_generic_error;
    const auto* api = reinterpret_cast<const scs_telemetry_init_params_v101_t*>(params);
    if (!api->register_for_event) return SCS_RESULT_generic_error;
    g_logPath = GetLogPath();
    WriteLine("CurPlayScreenBridge initialized; waiting for first frame.");
    if (api->register_for_event(SCS_TELEMETRY_EVENT_frame_start, OnFrameStart, nullptr) != SCS_RESULT_ok)
        return SCS_RESULT_generic_error;
    return SCS_RESULT_ok;
}

SCSAPI_VOID scs_telemetry_shutdown(void) {
    curplay::renderer::ShutdownScreenRenderer();
    g_finished = true;
    WriteLine("CurPlayScreenBridge shutdown.");
}
