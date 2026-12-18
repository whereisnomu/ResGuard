#pragma once

#include "shared_state.h"

namespace resguard {

bool InstallPresentHook(SharedState* state);
void UninstallPresentHook();

} // namespace resguard
