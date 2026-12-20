#pragma once
#include "FrameProtocol.h"
#include <Windows.h>
#include <cstdint>
#include <vector>

namespace curplay::bridge {
class FrameReader final {
public:
    FrameReader() = default;
    ~FrameReader();
    FrameReader(const FrameReader&) = delete;
    FrameReader& operator=(const FrameReader&) = delete;
    bool Open() noexcept;
    bool ReadLatest(std::vector<std::uint8_t>& pixels, FrameInfo& info) noexcept;
    void Close() noexcept;
private:
    HANDLE mapping_{};
    const std::uint8_t* view_{};
    std::size_t viewSize_{};
};
} // namespace curplay::bridge
