#pragma once

#include "shared_state.h"

namespace resguard {

void StartOverlayThread(SharedState* state);
void StopOverlayThread();

} // namespace resguard
