#include "FrameReader.h"
#include <cassert>
#include <cstring>

int main() {
    using namespace curplay::bridge;

    FrameHeader h{};
    h.magic = kMagic; h.version = kProtocolVersion;
    h.width = 960; h.height = 540; h.stride = h.width * 4;
    h.frameBytes = h.stride * h.height;
    assert(IsValidHeader(h));
    h.magic = 0; assert(!IsValidHeader(h));
    h.magic = kMagic; h.width = kMaximumWidth + 1; assert(!IsValidHeader(h));
    h.width = 960; h.stride = 12; assert(!IsValidHeader(h));

    // Exercise the real reader against a named mapping created by this test.
    // The producer side is writable; FrameReader itself must open it read-only.
    constexpr std::size_t capacity =
        kHeaderSize + static_cast<std::size_t>(kMaximumWidth) * kMaximumHeight * kBytesPerPixel;
    HANDLE producerMapping = CreateFileMappingW(
        INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE,
        static_cast<DWORD>((static_cast<unsigned long long>(capacity) >> 32) & 0xffffffff),
        static_cast<DWORD>(capacity & 0xffffffff), kMappingName);
    assert(producerMapping != nullptr);
    assert(GetLastError() != ERROR_ALREADY_EXISTS);

    auto* producerView = static_cast<std::uint8_t*>(
        MapViewOfFile(producerMapping, FILE_MAP_WRITE, 0, 0, capacity));
    assert(producerView != nullptr);

    FrameHeader live{};
    live.magic = kMagic;
    live.version = kProtocolVersion;
    live.width = 2;
    live.height = 2;
    live.stride = 2 * kBytesPerPixel;
    live.frameBytes = live.stride * live.height;
    live.sequence = 2; // even means a complete frame
    std::memcpy(producerView, &live, sizeof(live));
    const std::uint8_t expected[16] = {
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16
    };
    std::memcpy(producerView + kHeaderSize, expected, sizeof(expected));
    MemoryBarrier();

    FrameReader reader;
    std::vector<std::uint8_t> pixels;
    FrameInfo info{};
    assert(reader.ReadLatest(pixels, info));
    assert(info.width == 2 && info.height == 2 && info.stride == 8);
    assert(pixels.size() == sizeof(expected));
    assert(std::memcmp(pixels.data(), expected, sizeof(expected)) == 0);

    reader.Close();
    UnmapViewOfFile(producerView);
    CloseHandle(producerMapping);
    return 0;
}
