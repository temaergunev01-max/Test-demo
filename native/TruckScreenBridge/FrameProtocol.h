#pragma once
#include <cstddef>
#include <cstdint>

namespace curplay::bridge {
inline constexpr std::uint32_t kMagic = 0x43504652; // CPFR
inline constexpr std::uint32_t kProtocolVersion = 1;
inline constexpr std::uint32_t kHeaderSize = 64;
inline constexpr std::uint32_t kMaximumWidth = 1920;
inline constexpr std::uint32_t kMaximumHeight = 1080;
inline constexpr std::uint32_t kBytesPerPixel = 4;
inline constexpr wchar_t kMappingName[] = L"Local\\CurPlayTruckScreenFrame";

#pragma pack(push, 1)
struct FrameHeader final {
    std::uint32_t magic, version, width, height, stride, frameBytes, sequence, reserved;
    std::uint8_t padding[32];
};
#pragma pack(pop)

static_assert(sizeof(FrameHeader) == kHeaderSize);
static_assert(offsetof(FrameHeader, sequence) == 24);

struct FrameInfo final {
    std::uint32_t width{}, height{}, stride{}, sequence{};
};

inline bool IsValidHeader(const FrameHeader& h) noexcept {
    if (h.magic != kMagic || h.version != kProtocolVersion) return false;
    if (h.width == 0 || h.width > kMaximumWidth || h.height == 0 || h.height > kMaximumHeight) return false;
    if (h.stride != h.width * kBytesPerPixel) return false;
    return h.frameBytes == h.stride * h.height;
}
} // namespace curplay::bridge
