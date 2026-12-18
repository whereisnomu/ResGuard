#pragma once

#include "shared_state.h"

#include <windows.h>

#include <string>

namespace resguard {

class SharedMemory {
public:
    SharedMemory() = default;
    ~SharedMemory() { Close(); }

    SharedMemory(const SharedMemory&) = delete;
    SharedMemory& operator=(const SharedMemory&) = delete;

    bool Create(uint32_t processId);
    void Close();
    SharedState* Get() const { return state_; }

private:
    std::wstring name_;
    HANDLE mapping_ = nullptr;
    SharedState* state_ = nullptr;
};

} // namespace resguard
