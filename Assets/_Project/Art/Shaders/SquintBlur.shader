// 사격 실눈의 흐림. URP 렌더러의 Full Screen Pass(투명 물체 전)로 그린다.
// 가운데 타원은 살짝만, 바깥으로 갈수록 많이 흐리다. 값은 ScreenEffects가 전역 값으로 넣는다.
// 투명 물체(자막, 안내 글자, UI)는 이 뒤에 그려져서 흐려지지 않는다.
Shader "BombDefuse/SquintBlur"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off
        Blend Off

        Pass
        {
            Name "SquintBlur"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // 0 = 흐림 없음, 1 = 가장 흐림
            float _SquintBlurAmount;
            // 맑은 타원 크기 배율 (1 = 가장 가늘게 뜬 눈, 클수록 넓게 맑음)
            float _SquintBlurClear;
            // x: 가운데 흐림 반지름, y: 가장자리 흐림 반지름 (화면 높이 비율), z: 맑은 타원 가로, w: 세로 (화면 반 기준)
            float4 _SquintBlurParams;

            static const int k_Taps = 12;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                if (_SquintBlurAmount <= 0.001)
                    return color;

                float2 p = (uv - 0.5) * 2.0;
                float2 axes = max(_SquintBlurParams.zw * _SquintBlurClear, 0.001);
                float d = length(p / axes);
                float edge = smoothstep(0.6, 2.0, d);
                float radius = lerp(_SquintBlurParams.x, _SquintBlurParams.y, edge) * _SquintBlurAmount;
                float aspect = _ScreenParams.y / _ScreenParams.x;

                // 해바라기 배치로 원 안을 고르게 집어 평균 낸다.
                // 픽셀마다 배치를 돌려서 같은 모양이 겹쳐 보이는 잔상 대신 고운 결이 되게 한다
                float2 pixel = uv * _ScreenParams.xy;
                float spin = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715)))) * 6.2831853;
                half4 sum = color;
                [unroll]
                for (int i = 0; i < k_Taps; i++)
                {
                    float r = sqrt((i + 0.5) / k_Taps) * radius;
                    float a = i * 2.39996 + spin;
                    float2 offset = float2(cos(a) * aspect, sin(a)) * r;
                    sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + offset);
                }
                return sum / (k_Taps + 1);
            }
            ENDHLSL
        }
    }
}
