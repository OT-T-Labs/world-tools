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

// The flying traffic's lanes, evaluated per vertex (City Traffic / City Traffic Glow). Since 2026-10-11 the motion lives in
// the OTT Vertex Drive package (VertexDrive.cginc: carFrame, stopDelay, density ranks, the lane types 0 line, 1 loop,
// 2 street, 3 hover, 4 dock and the signal stops) and this file forwards to it, so the city's shaders, the planner's
// preview (VDMotion) and the package's own shaders share one implementation. The city's networks are
// Assets/Cyrus/City/Vertex Drive (CityVertexDrive.cs).

#ifndef CITY_TRAFFIC_INCLUDED
#define CITY_TRAFFIC_INCLUDED

#include "Packages/de.ott-labs.ott-vertex-drive/Shaders/VertexDrive.cginc"

#endif
