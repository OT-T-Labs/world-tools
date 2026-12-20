// The camera depth texture can be switched off (a lower quality setting switches off the Depth Light that forces it,
// which saves the depth prepass). The world's quality control or the weather driver sets _UdonDepthOff to 1 then, and
// every shader that reads _CameraDepthTexture takes its fallback instead of whatever the texture slot still holds.
// Unset (0, the editor and the full quality) nothing changes.

#ifndef WORLD_DEPTH_GATE_INCLUDED
#define WORLD_DEPTH_GATE_INCLUDED

float _UdonDepthOff;
#define DEPTH_OFF (_UdonDepthOff > 0.5)

#endif
