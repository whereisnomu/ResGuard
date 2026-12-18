#include "ipc.h"

namespace resguard {

bool SharedMemory::Create(uint32_t processId) {
    Close();
    name_ = L"Local\\ResGuard.Hook." + std::to_wstring(processId);

    mapping_ = CreateFileMappingW(
        INVALID_HANDLE_VALUE,
        nullptr,
        PAGE_READWRITE,
        0,
        sizeof(SharedState),
        name_.c_str());
    if (mapping_ == nullptr) {
        return false;
    }

    auto* view = static_cast<SharedState*>(
        MapViewOfFile(mapping_, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(SharedState)));
    if (view == nullptr) {
        CloseHandle(mapping_);
        mapping_ = nullptr;
        return false;
    }

    state_ = view;
    state_->magic = kSharedMagic;
    state_->version = kSharedVersion;
    state_->size = sizeof(SharedState);
    state_->status = kStatusInitializing;
    return true;
}

void SharedMemory::Close() {
    if (state_ != nullptr) {
        UnmapViewOfFile(state_);
        state_ = nullptr;
    }
    if (mapping_ != nullptr) {
        CloseHandle(mapping_);
        mapping_ = nullptr;
    }
}

} // namespace resguard
