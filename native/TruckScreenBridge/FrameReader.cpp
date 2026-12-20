#include "FrameReader.h"
#include <cstring>

namespace curplay::bridge {
namespace {
// The sequence field is naturally 4-byte aligned (offset 24). On Windows x86/x64,
// aligned 32-bit loads are atomic. Keep this mapping read-only: using
// InterlockedCompareExchange here would require write access to the shared view.
LONG ReadSequence(const volatile LONG* sequenceAddress) noexcept {
    const LONG value = *sequenceAddress;
    MemoryBarrier();
    return value;
}
} // namespace

FrameReader::~FrameReader() { Close(); }

bool FrameReader::Open() noexcept {
    if (view_) return true;
    mapping_ = OpenFileMappingW(FILE_MAP_READ, FALSE, kMappingName);
    if (!mapping_) return false;
    viewSize_ = kHeaderSize + static_cast<std::size_t>(kMaximumWidth) * kMaximumHeight * kBytesPerPixel;
    view_ = static_cast<const std::uint8_t*>(MapViewOfFile(mapping_, FILE_MAP_READ, 0, 0, viewSize_));
    if (!view_) { Close(); return false; }
    return true;
}

bool FrameReader::ReadLatest(std::vector<std::uint8_t>& pixels, FrameInfo& info) noexcept {
    if (!Open()) return false;
    const auto* sequenceAddress =
        reinterpret_cast<const volatile LONG*>(view_ + offsetof(FrameHeader, sequence));

    const LONG before = ReadSequence(sequenceAddress);
    if (before <= 0 || (before & 1) != 0) return false;

    FrameHeader header{};
    std::memcpy(&header, view_, sizeof(header));
    if (!IsValidHeader(header)) return false;
    const std::size_t required = kHeaderSize + header.frameBytes;
    if (required > viewSize_) return false;

    try { pixels.resize(header.frameBytes); }
    catch (...) { return false; }
    std::memcpy(pixels.data(), view_ + kHeaderSize, header.frameBytes);
    MemoryBarrier();

    const LONG after = ReadSequence(sequenceAddress);
    if (before != after || (after & 1) != 0) return false;

    info = { header.width, header.height, header.stride, static_cast<std::uint32_t>(after) };
    return true;
}

void FrameReader::Close() noexcept {
    if (view_) { UnmapViewOfFile(view_); view_ = nullptr; }
    if (mapping_) { CloseHandle(mapping_); mapping_ = nullptr; }
    viewSize_ = 0;
}
} // namespace curplay::bridge
