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

Shader "Hidden/OTT Labs/Rain Stop Height"
{
    // Editor only (the rain's stop map bake, world/rain_stop_maps): writes the world height of the surface into a float
    // target. The bake views the scene along the rain's slanted path (a sheared top-down ortho), so with the depth test
    // the target keeps the first surface a drop meets - where it dies. Both faces count (thin roofs, glass seen edge-on).
    SubShader
    {
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f { float4 pos : SV_POSITION; float y : TEXCOORD0; };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, vertex).xyz;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.y = wp.y;
                return o;
            }

            float4 frag(v2f i) : SV_Target { return float4(i.y, 0.0, 0.0, 1.0); }
            ENDCG
        }
    }
}
