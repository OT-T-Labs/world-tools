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

// An editor tool's view, used as a replacement shader: what is judged draws its number (red and green hold 16 bits,
// from the vertex colour or from _SeenId), every other opaque thing draws black and hides what is behind it, and what
// is cut out or see-through is not drawn and hides nothing. No material of a scene uses it.
Shader "Hidden/OTT Labs/Seen ID"
{
    Properties
    {
        _SeenId ("Number", Vector) = (0, 0, 0, 1)
        _SeenFromColor ("Number from the vertex colour", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "SeenID" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _SeenId;
            float _SeenFromColor;
            struct v2f { float4 pos : SV_POSITION; fixed4 col : COLOR; };
            v2f vert(appdata_full v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.col = v.color; return o; }
            fixed4 frag(v2f i) : SV_Target { return _SeenFromColor > 0.5 ? i.col : _SeenId; }
            ENDCG
        }
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            fixed4 frag() : SV_Target { return fixed4(0, 0, 0, 1); }
            ENDCG
        }
    }
}
