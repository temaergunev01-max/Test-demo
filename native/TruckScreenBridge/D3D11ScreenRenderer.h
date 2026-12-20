#pragma once

namespace curplay::renderer {
// Installs Direct3D 11 API-level hooks. No Prism3D addresses or game code patches are used.
bool InitializeScreenRenderer() noexcept;
void ShutdownScreenRenderer() noexcept;
}
