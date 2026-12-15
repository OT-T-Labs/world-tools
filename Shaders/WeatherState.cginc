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

// The world's weather for everything that shows it beyond the wet surfaces (those read RainState.cginc): the Rainy
// City Sky, the City Rain Bands field (and the emissive city shaders that attenuate through it), the outdoor plants
// (2026-10-01, user: "add another rain level: Storm: High winds, lots of lightning and rain ... make sure all states are
// represented in the skyshader"). TerminalController (TerminalApplication.sbn _u_WeatherGlobals) sets, whenever RAIN,
// STORM, FOG or TRAFFIC change:
//   _UdonWeatherTo / _UdonWeatherFrom     x rain amount, y wind, z lightning, w 1 (= set): the target and the state at
//                                         the change
//   _UdonWeather2To / _UdonWeather2From   x far traffic, y fog
//   _UdonWeatherAt                        the moment (_Time.y = Time.timeSinceLevelLoad in Udon)
//   _UdonWeatherClock                     the wind clock at that moment (UdonWindClock)
// Every channel runs linearly to its target in WEATHER_FADE seconds (the template mirrors it). Until Udon sets them
// (edit mode, the bakes: SkyBakes clears them first) every channel reads 1, the world's default: RAIN HEAVY, STORM on,
// FOG on, TRAFFIC normal. The values:
//   rain       0 off, 0.45 light, 1 heavy, 1.45 storm (RAIN levels)
//   wind       0.6 calm (STORM off), 1 gusty (STORM on), 2.2 gale (RAIN STORM)
//   lightning  0 none (STORM off), 1 the usual, 2.5 lots (RAIN STORM with STORM on)
//   traffic    TRAFFIC's density / 0.7 (0, 0.57, 1, 1.43)
//   fog        1 FOG on, 0.5 off
// UdonWindClock() is the integral of the wind over time: whatever drifts with the wind (clouds, rain shafts, scud,
// fog banks, the city's rain bands) runs on it, so a change speeds it up or slows it down smoothly; t x speed would
// jump the moment the speed changes.

#ifndef WEATHER_STATE_INCLUDED
#define WEATHER_STATE_INCLUDED

#define WEATHER_FADE 12.0

float4 _UdonWeatherFrom, _UdonWeatherTo, _UdonWeather2From, _UdonWeather2To;
float _UdonWeatherAt, _UdonWeatherClock;

float WeatherK()
{
    return saturate((_Time.y - _UdonWeatherAt) / WEATHER_FADE);
}

// x rain, y wind, z lightning, w far traffic
float4 UdonWeather()
{
    if (_UdonWeatherTo.w < 0.5) return float4(1.0, 1.0, 1.0, 1.0);
    float k = WeatherK();
    return float4(lerp(_UdonWeatherFrom.xyz, _UdonWeatherTo.xyz, k), lerp(_UdonWeather2From.x, _UdonWeather2To.x, k));
}

// fog: 1 FOG on, 0.5 off
float UdonWeatherFog()
{
    if (_UdonWeatherTo.w < 0.5) return 1.0;
    return lerp(_UdonWeather2From.y, _UdonWeather2To.y, WeatherK());
}

// the wind clock: seconds at the wind's pace (= _Time.y while unset)
float UdonWindClock()
{
    float t = _Time.y;
    if (_UdonWeatherTo.w < 0.5) return t;
    float w0 = _UdonWeatherFrom.y, w1 = _UdonWeatherTo.y;
    float u = clamp(t - _UdonWeatherAt, 0.0, WEATHER_FADE);
    return _UdonWeatherClock + w0 * u + (w1 - w0) * u * u / (2.0 * WEATHER_FADE)
         + w1 * max(t - _UdonWeatherAt - WEATHER_FADE, 0.0);
}

// the rain's visual weight: light 0.45, heavy 1, a storm a little more than heavy (1.27)
float WeatherRainGain(float rain)
{
    return rain < 1.0 ? rain : 1.0 + (rain - 1.0) * 0.6;
}

// how much of a gale (0 up to gusty, 1 at RAIN STORM's wind) and of a calm (1 at STORM off)
float WeatherGale(float wind) { return saturate((wind - 1.0) / 1.2); }
float WeatherCalm(float wind) { return saturate((1.0 - wind) / 0.4); }

#endif
