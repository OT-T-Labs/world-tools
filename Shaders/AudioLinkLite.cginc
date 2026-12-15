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

// AudioLink for the world's own shaders (2026-11-05, user: "Please add audio link to the world. Add a button for the
// skyroof lights to turn it off and on. As a easteregg, it should also make the static FM holo logo show a real
// spectrogram instead of the animated one"). The AudioLink package (com.llealloo.audiolink, set up by AudioLinkSetup.cs)
// analyses the video wall's AudioLink speaker and publishes its data texture globally as _AudioTexture. This reads it
// the way AudioLink.cginc does (point loads), without including the package, so the shaders also compile in a project
// without AudioLink (the Quest copy): there the texture is Unity's 4 x 4 default and alAvailable() is false. Disabling
// AudioLink unbinds the texture as well. Blocks as in AudioLink.cginc 3.1:
//   AL_DFT         (0, 4)   240 bins, 24 per octave from 13.75 Hz, over two rows of 128; .g = the EQ'd magnitude the
//                           4-band analysis averages
//   AL_FILTERED    (0, 28)  the four bands (y: bass, low mids, high mids, treble), x = 16 smoothing levels, 0 the slowest
//   AL_FILTEREDVU  (24, 28) the filtered loudness, x = speed 0 (slowest) .. 3; .r = the left channel's RMS

#ifndef CYRUS_AUDIOLINK_LITE
#define CYRUS_AUDIOLINK_LITE

#ifndef AUDIOLINK_CGINC_INCLUDED
Texture2D<float4> _AudioTexture;
#endif

#define AL_DFT        uint2(0, 4)
#define AL_FILTERED   uint2(0, 28)
#define AL_FILTEREDVU uint2(24, 28)
#define AL_BINS       240

float4 alData(uint2 xy)
{
    return _AudioTexture.Load(int3(xy, 0));
}

bool alAvailable()
{
    uint w, h;
    _AudioTexture.GetDimensions(w, h);
    return w > 16;
}

// the EQ'd DFT magnitude at a fractional bin (0 .. 239), across the two rows
float alDft(float bin)
{
    bin = clamp(bin, 0.0, AL_BINS - 1.001);
    uint b0 = (uint)bin, b1 = b0 + 1;
    float a = alData(AL_DFT + uint2(b0 % 128, b0 / 128)).g;
    float b = alData(AL_DFT + uint2(b1 % 128, b1 / 128)).g;
    return lerp(a, b, frac(bin));
}

// band 0 (bass) .. 3 (treble) at smoothing level 0 (slowest) .. 15 (raw)
float alBand(uint band, uint smoothing)
{
    return alData(AL_FILTERED + uint2(smoothing, band)).r;
}

// the filtered loudness (RMS) at speed 0 (slowest) .. 3
float alLoudness(uint speed)
{
    return alData(AL_FILTEREDVU + uint2(speed, 0)).r;
}

#endif
