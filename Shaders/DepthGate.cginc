// The camera depth texture can be switched off (Penthouse OS QUALITY, BALANCED and PERFORMANCE: the Depth Light that
// forces it goes off, which saves the depth prepass). TerminalController sets _UdonDepthOff to 1 then, and every shader
// that reads _CameraDepthTexture takes its fallback instead of whatever the texture slot still holds. Unset (0, the
// editor and FULL) nothing changes.

#ifndef CYRUS_DEPTH_GATE_INCLUDED
#define CYRUS_DEPTH_GATE_INCLUDED

float _UdonDepthOff;
#define DEPTH_OFF (_UdonDepthOff > 0.5)

#endif
