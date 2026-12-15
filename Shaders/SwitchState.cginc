// MIT License
//
// Copyright (c) 2026 Cyrie
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

#ifndef OTT_SWITCH_STATE_INCLUDED
#define OTT_SWITCH_STATE_INCLUDED

// The records SharedSwitch.cs writes into a renderer's property block, played out on the GPU (nothing runs per frame):
//   _SwitchAnim   = from, to, start (_Time.y), rate                      the switch level, a short linear ramp
//   _SwitchLag    = fast level, slow level (both at the change), start, target
//   _SwitchLagTau = fast rise, fast fall, slow rise, slow fall (seconds)  x > 0 marks a lag record
// The lags are first-order: they carry on from where they were at the change, so steam that has built up does not jump
// when the switch is flipped quickly. Without a record (edit mode) every level is _PreviewOn.

float4 _SwitchAnim, _SwitchLag, _SwitchLagTau;
float _PreviewOn;

float SwitchAt(float t)
{
    if (_SwitchAnim.w <= 0.0) return _PreviewOn;
    float span = _SwitchAnim.y - _SwitchAnim.x;
    float p = saturate((t - _SwitchAnim.z) * _SwitchAnim.w / max(abs(span), 1e-4));
    return _SwitchAnim.x + span * p;
}

// x = fast lag, y = slow lag
float2 SwitchLagAt(float t)
{
    if (_SwitchLagTau.x <= 0.0) return _PreviewOn.xx;
    float dt = max(t - _SwitchLag.z, 0.0);
    float2 tau = _SwitchLag.w > 0.5 ? _SwitchLagTau.xz : _SwitchLagTau.yw;
    return _SwitchLag.w + (_SwitchLag.xy - _SwitchLag.w) * exp(-dt / max(tau, 0.05));
}

#endif
