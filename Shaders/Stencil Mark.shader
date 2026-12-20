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

Shader "OTT Labs/Stencil Mark"
{
    // Marks the visible pixels of a surface in one stencil bit and draws nothing; a later shader that tests the bit
    // leaves those pixels alone (a dim over the view that skips a screen, or a floor that is not drawn where a shaft
    // opens: OTT Labs/Wet Facade's _HoleBit). Its queue draws it after every opaque and cutout queue (avatars
    // included) with the depth test on, so whatever stands in front of the surface is not marked; a mark that must
    // come before the surface it cuts gets an earlier queue on its material. Pulled 1 unit forward to win against the
    // surface's own depth.
    Properties
    {
        [IntRange] _StencilBit ("Stencil Bit", Range(1, 255)) = 128
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Culling", Int) = 2
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest+51" "RenderType" = "Opaque" "IgnoreProjector" = "True" "ForceNoShadowCasting" = "True" "DisableBatching" = "True" }

        Pass
        {
            Cull [_Cull]
            ZWrite Off
            ZTest LEqual
            ColorMask 0
            Offset -1, -1
            Stencil
            {
                Ref [_StencilBit]
                WriteMask [_StencilBit]
                Comp Always
                Pass Replace
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return 0;
            }
            ENDCG
        }
    }
}
