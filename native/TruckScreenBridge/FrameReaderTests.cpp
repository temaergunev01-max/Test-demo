#include "FrameProtocol.h"
#include <cassert>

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
    return 0;
}
