// Day / night sky for the village. All colours are driven by DayNightCycle at runtime.
// Gradient zenith -> horizon, a warm glow around the sun (sunrise / sunset band), sun disk,
// moon with a soft halo, twinkling stars that fade in at dusk.
Shader "Vineyard/Sky Day Night"
{
    Properties
    {
        _ZenithColor ("Zenith", Color) = (0.26, 0.5, 0.86, 1)
        _HorizonColor ("Horizon", Color) = (0.7, 0.81, 0.92, 1)
        _GroundColor ("Below Horizon", Color) = (0.62, 0.68, 0.7, 1)
        _HorizonSharpness ("Horizon Sharpness", Range(1, 8)) = 3.2
        _GlowColor ("Sun Glow", Color) = (1, 0.9, 0.75, 1)
        _GlowStrength ("Sun Glow Strength", Range(0, 2)) = 0.1
        _SunDir ("Sun Direction", Vector) = (0.4, 0.6, -0.5, 0)
        [HDR] _SunColor ("Sun Disk", Color) = (6, 5.3, 4.4, 1)
        _SunSize ("Sun Size (cos)", Range(0.999, 0.99999)) = 0.99965
        _MoonDir ("Moon Direction", Vector) = (-0.4, 0.6, 0.5, 0)
        [HDR] _MoonColor ("Moon", Color) = (1, 1.15, 1.6, 1)
        _StarIntensity ("Stars", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor, _HorizonColor, _GroundColor, _GlowColor, _SunColor, _MoonColor;
                float4 _SunDir, _MoonDir;
                float _HorizonSharpness, _GlowStrength, _SunSize, _StarIntensity;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            float Hash31(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            // One layer of stars: a random point in each cell of a 3D grid laid over the sky sphere.
            float Stars(float3 d, float scale, float density, float size)
            {
                float3 p = d * scale;
                float3 cell = floor(p);
                float h = Hash31(cell);
                if (h < 1.0 - density) return 0;
                float3 sp = cell + 0.2 + Hash33(cell) * 0.6;
                float dist = length(p - sp);
                float twinkle = 0.65 + 0.35 * sin(_Time.y * (1.3 + h * 3.0) + h * 80.0);
                float bright = pow(Hash31(cell + 17.0), 3.0) * 1.6 + 0.25;
                return smoothstep(size, 0.0, dist) * bright * twinkle;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float y = d.y;
                float3 sunDir = normalize(_SunDir.xyz);
                float3 moonDir = normalize(_MoonDir.xyz);

                // Base gradient. Slight lift just above the horizon keeps the silhouette of the mountains readable.
                float up = saturate(y);
                float horizonMix = pow(1.0 - up, _HorizonSharpness);
                float3 col = lerp(_ZenithColor.rgb, _HorizonColor.rgb, horizonMix);
                col = lerp(col, _GroundColor.rgb, smoothstep(0.0, -0.12, y));

                // Warm glow around the sun, strongest along the horizon (sunrise / sunset band).
                float sd = dot(d, sunDir);
                float toward = saturate(sd * 0.5 + 0.5);
                float band = exp(-abs(y) * 7.0);
                float broad = pow(toward, 5.0);
                float tight = pow(saturate(sd), 48.0);
                col += _GlowColor.rgb * _GlowStrength * (broad * (0.25 + 0.9 * band) + tight * 0.8);

                // Sun disk (hidden below the horizon).
                float above = smoothstep(-0.01, 0.01, y);
                float disk = smoothstep(_SunSize, _SunSize + (1.0 - _SunSize) * 0.35, sd);
                col += _SunColor.rgb * disk * above;

                // Moon: crisp disk, soft halo, a little shading on one side.
                float md = dot(d, moonDir);
                float moonDisk = smoothstep(0.99955, 0.99975, md);
                float3 side = normalize(cross(moonDir, float3(0, 1, 0)) + 1e-4);
                float3 inDisk = d - moonDir * md;
                float phase = smoothstep(-0.75, 0.1, dot(inDisk / max(length(inDisk), 1e-5), side));   // waxing gibbous
                float halo = pow(saturate(md), 400.0) * 0.35 + pow(saturate(md), 40.0) * 0.06;
                col += _MoonColor.rgb * (moonDisk * lerp(0.35, 1.0, phase) + halo) * above;

                // Stars, fading towards the horizon haze and around the moon.
                if (_StarIntensity > 0.001)
                {
                    float s = Stars(d, 70.0, 0.05, 0.075) + Stars(d, 140.0, 0.06, 0.09) * 0.5;
                    float fade = smoothstep(0.02, 0.35, y) * (1.0 - pow(saturate(md), 30.0) * 0.8);
                    float3 starCol = lerp(float3(0.75, 0.85, 1.0), float3(1.0, 0.9, 0.75), Hash31(floor(d * 70.0) + 5.0));
                    col += starCol * s * fade * _StarIntensity * 1.4;
                    // faint milky band across the sky
                    float3 axis = normalize(float3(0.35, 0.25, 0.9));
                    float mw = exp(-pow(dot(d, axis) * 3.2, 2.0)) * smoothstep(0.0, 0.4, y);
                    col += float3(0.06, 0.07, 0.11) * mw * _StarIntensity;
                }

                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
