// AMD (late dry, geographic atrophy) gaze-locked mask.
// Full-screen pass on each eye's finished image, run by URP's Full Screen Pass Renderer Feature.
// All values are global shader properties (_AMD_*) set every frame by AMDMaskController.
// With no controller in the scene, _AMD_Mode is 0 and the image passes through unchanged.
Shader "AMD/GazeMask"
{
    Properties
    {
        [HideInInspector] _AMD_PreviewGazeOnly ("Preview gaze only", Float) = 0
        [HideInInspector] _AMD_PreviewGazeTan ("Preview gaze tangent", Vector) = (0, 0, 0, 0)
        [HideInInspector] _AMD_PreviewProjection ("Preview projection", Vector) = (1, 1, 0, 0)
        [HideInInspector] _AMD_PreviewMaskOverlay ("Preview mask overlay", Float) = 0
        [HideInInspector] _AMD_PreviewEye ("Preview eye", Float) = 0
        [HideInInspector] _AMD_PreviewContour ("Operator contour", Float) = 0
        [HideInInspector] _AMD_PreviewRight ("Preview uses the right eye's mask", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            Name "AMDGazeMask"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // Set every frame by AMDMaskController. All sizes in degrees.
            float4 _AMD_GazeTanL, _AMD_GazeTanR;  // xy = fixation in each eye's tangent space
            float4 _AMD_ProjL, _AMD_ProjR;        // each eye's projection (m00, m11, m02, m12)
            // Per eye (L/R): up to 8 blind spots, each relative to that eye's gaze, and whether the eye
            // has any at all (0 = healthy eye, image passes through).
            //   Geom   = (offset x, offset y, core radius before bumps, distortion ring width)
            //   ShapeA / ShapeP = bump amplitudes / phases (2-, 3-, 4-, 5-lobed)
            //   Fx     = (soft edge, blur reach from the spot's centre, distortion strength, surround-fill distance)
            #define AMD_MAX_BLOBS 8
            float _AMD_BlobCountL, _AMD_BlobCountR;
            float4 _AMD_BlobGeomL[AMD_MAX_BLOBS], _AMD_BlobGeomR[AMD_MAX_BLOBS];
            float4 _AMD_BlobShapeAL[AMD_MAX_BLOBS], _AMD_BlobShapeAR[AMD_MAX_BLOBS];
            float4 _AMD_BlobShapePL[AMD_MAX_BLOBS], _AMD_BlobShapePR[AMD_MAX_BLOBS];
            float4 _AMD_BlobFxL[AMD_MAX_BLOBS], _AMD_BlobFxR[AMD_MAX_BLOBS];
            float _AMD_RadiusDegL, _AMD_RadiusDegR;   // first spot's core radius (NEI-style mode)
            float _AMD_BlurOuterDegL, _AMD_BlurOuterDegR;
            float _AMD_EyeEnabledL, _AMD_EyeEnabledR;
            float _AMD_MonoRight;                 // ordinary (non-stereo) camera shows the right eye's mask
            float _AMD_PreviewRight;              // desktop preview shows the right eye's mask
            float _AMD_Mode;                      // 0 off, 1 v1 mask, 2 NEI-style
            float _AMD_EdgeDeg, _AMD_GreyMix;
            float _AMD_WarpWidthDeg, _AMD_WarpAmpDeg, _AMD_WarpWaveDeg;
            float _AMD_BlurPeakDeg, _AMD_Border;
            float _AMD_FlipY, _AMD_ShowGaze;
            float _AMD_EyeComparison; // 0 off, 1 left dot, 2 right dot
            float _AMD_StereoEnabled;
            float4x4 _AMD_ViewToGuideL, _AMD_ViewToGuideR, _AMD_PreviewViewToGuide;
            float4x4 _AMD_ViewToStatusL, _AMD_ViewToStatusR, _AMD_PreviewViewToStatus;
            float3 _AMD_EyePositionL, _AMD_EyePositionR;
            float _AMD_PreviewGazeOnly, _AMD_PreviewMaskOverlay;
            float4 _AMD_PreviewGazeTan, _AMD_PreviewProjection;
            float _AMD_PreviewEye; // 0 live render, 1 left preview, 2 right preview
            float _AMD_PreviewContour;

            #define D2R 0.01745329
            static const float2 kDisc[12] = {
                float2(0.4, 0), float2(0, 0.4), float2(-0.4, 0), float2(0, -0.4),
                float2(0.85, 0), float2(0.6, 0.6), float2(0, 0.85), float2(-0.6, 0.6),
                float2(-0.85, 0), float2(-0.6, -0.6), float2(0, -0.85), float2(0.6, -0.6) };

            float2 UVToTan(float2 uv, float4 P)
            {
                float2 ndc = uv * 2 - 1;
                if (_AMD_FlipY > 0.5) ndc.y = -ndc.y;
                return float2((ndc.x + P.z) / P.x, (ndc.y + P.w) / P.y);
            }
            float2 TanToUV(float2 t, float4 P)
            {
                float2 ndc = float2(t.x * P.x - P.z, t.y * P.y - P.w);
                if (_AMD_FlipY > 0.5) ndc.y = -ndc.y;
                return ndc * 0.5 + 0.5;
            }
            float3 Tap(float2 t, float4 P)
            {
                return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, TanToUV(t, P)).rgb;
            }
            // Scotoma radius (deg) in direction th for one eye: irregular, fixed per session.
            float Radius(float th, float baseRadius, float4 shapeA, float4 shapeP)
            {
                return baseRadius * (1 + shapeA.x * sin(2 * th + shapeP.x) + shapeA.y * sin(3 * th + shapeP.y)
                                       + shapeA.z * sin(4 * th + shapeP.z) + shapeA.w * sin(5 * th + shapeP.w));
            }
            float3 Blur(float2 t, float radDeg, float4 P)   // 13-tap disc blur
            {
                if (radDeg < 0.02) return Tap(t, P);
                float r = radDeg * D2R; float3 s = Tap(t, P);
                [unroll] for (int i = 0; i < 12; i++) s += Tap(t + kDisc[i] * r, P);
                return s / 13;
            }
            // Colour from OUTSIDE the patch only, sampled fillPad degrees beyond its outline.
            float3 SurroundFill(float2 g, float th, float4 P, float baseRadius, float4 shapeA, float4 shapeP, float fillPad)
            {
                float3 sum = 0; float wsum = 0; float o = 0.75 * D2R;
                [unroll] for (int i = 0; i < 12; i++)
                {
                    float a = i * (6.2831853 / 12);
                    float2 p = g + float2(cos(a), sin(a)) * (Radius(a, baseRadius, shapeA, shapeP) + fillPad) * D2R;
                    float3 c = (Tap(p + float2(o, 0), P) + Tap(p - float2(o, 0), P)
                              + Tap(p + float2(0, o), P) + Tap(p - float2(0, o), P)) * 0.25;
                    float da = atan2(sin(th - a), cos(th - a));
                    float w = exp(-2 * da * da);       // nearby directions count most
                    sum += c * w; wsum += w;
                }
                return sum / wsum;
            }

            // One blind spot's data for the chosen eye.
            void Blob(bool left, int i, out float4 geom, out float4 shapeA, out float4 shapeP, out float4 fx)
            {
                geom = left ? _AMD_BlobGeomL[i] : _AMD_BlobGeomR[i];
                shapeA = left ? _AMD_BlobShapeAL[i] : _AMD_BlobShapeAR[i];
                shapeP = left ? _AMD_BlobShapePL[i] : _AMD_BlobShapePR[i];
                fx = left ? _AMD_BlobFxL[i] : _AMD_BlobFxR[i];
            }

            bool HitsInstructionGuide(float2 tangent, float4x4 viewToGuide)
            {
                // The guide is the front face of a unit cube in its own local space.
                float3 origin = mul(viewToGuide, float4(0, 0, 0, 1)).xyz;
                float3 ray = mul(viewToGuide, float4(tangent, -1, 0)).xyz;
                if (origin.z >= -0.5 || ray.z <= 0.00001)
                    return false;

                float distance = (-0.5 - origin.z) / ray.z;
                float2 hit = origin.xy + ray.xy * distance;
                return all(abs(hit) <= 0.5);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                bool preview = _AMD_PreviewEye > 0.5;
                if (_AMD_Mode < 0.5 && (!preview || _AMD_PreviewGazeOnly < 0.5))
                    return half4(src, 1);

                bool leftEye = unity_StereoEyeIndex == 0;
                bool comparing = _AMD_EyeComparison > 0.5;
                #if !defined(USING_STEREO_MATRICES)
                if (_AMD_StereoEnabled > 0.5 && !preview)
                {
                    // URP supplies the active eye's camera position in XR multipass.
                    float3 eyeSeparation = _AMD_EyePositionR - _AMD_EyePositionL;
                    float3 eyeMidpoint = (_AMD_EyePositionL + _AMD_EyePositionR) * 0.5;
                    leftEye = dot(_WorldSpaceCameraPos - eyeMidpoint, eyeSeparation) <= 0;
                }
                #endif
                // Which eye's blind spot to draw: the eye being rendered; for the desktop preview or an
                // ordinary (non-stereo) camera, the eye chosen on the desktop.
                bool maskLeft = preview ? _AMD_PreviewRight < 0.5
                              : (_AMD_StereoEnabled > 0.5 ? leftEye : _AMD_MonoRight < 0.5);
                float baseRadius = maskLeft ? _AMD_RadiusDegL : _AMD_RadiusDegR;
                int blobCount = (int)min(maskLeft ? _AMD_BlobCountL : _AMD_BlobCountR, AMD_MAX_BLOBS);
                bool eyeMasked = (maskLeft ? _AMD_EyeEnabledL : _AMD_EyeEnabledR) > 0.5;

                float4 P = preview ? _AMD_PreviewProjection : (leftEye ? _AMD_ProjL : _AMD_ProjR);
                float2 g = preview ? _AMD_PreviewGazeTan.xy : (leftEye ? _AMD_GazeTanL.xy : _AMD_GazeTanR.xy);
                float2 t = UVToTan(uv, P);
                if (!preview || _AMD_PreviewGazeOnly < 0.5)
                {
                    float4x4 viewToGuide = _AMD_ViewToGuideL;
                    if (preview)
                        viewToGuide = _AMD_PreviewViewToGuide;
                    else if (!leftEye)
                        viewToGuide = _AMD_ViewToGuideR;

                    float4x4 viewToStatus = _AMD_ViewToStatusL;
                    if (preview)
                        viewToStatus = _AMD_PreviewViewToStatus;
                    else if (!leftEye)
                        viewToStatus = _AMD_ViewToStatusR;

                    if (HitsInstructionGuide(t, viewToGuide) || HitsInstructionGuide(t, viewToStatus))
                        return half4(src, 1);
                }
                float ecc = degrees(acos(saturate(dot(normalize(float3(t, 1)), normalize(float3(g, 1))))));

                if (comparing && !preview)
                {
                    bool dotEye = leftEye == (_AMD_EyeComparison < 1.5);
                    if (dotEye)
                        return ecc < 0.25 ? half4(1, 0, 0, 1) : half4(src, 1);
                }
                else if (!preview && _AMD_ShowGaze > 0.5 && ecc < 0.25)
                {
                    return half4(1, 0, 0, 1);
                }

                if (preview && _AMD_PreviewGazeOnly > 0.5)
                    return ecc < 0.25 ? half4(1, 0, 0, 1) : half4(src, 1);

                // Healthy eye: no blind spot, no blur, no distortion.
                if (!eyeMasked)
                    return half4(src, 1);


                if (_AMD_Mode > 1.5 && !(preview && _AMD_PreviewEye > 2.5))   // NEI-style: whole-frame blur + opaque grey disc
                {
                    if (preview && _AMD_PreviewMaskOverlay > 0.5)
                    {
                        float opacityNEI = 1 - smoothstep(baseRadius - _AMD_EdgeDeg * 0.5, baseRadius + _AMD_EdgeDeg * 0.5, ecc);
                        float outlineNEI = 1 - smoothstep(0.08, 0.20, abs(ecc - baseRadius));
                        float3 overlayNEI = lerp(src, float3(0.42, 0.42, 0.42), opacityNEI * 0.65);
                        return half4(lerp(overlayNEI, float3(0.9, 0.9, 0.9), outlineNEI), 1);
                    }
                    float3 c = Blur(t, _AMD_BlurPeakDeg, P);
                    float a = 1 - smoothstep(baseRadius - _AMD_EdgeDeg * 0.5, baseRadius + _AMD_EdgeDeg * 0.5, ecc);
                    return half4(lerp(c, float3(0.45, 0.45, 0.45), a), 1);
                }

                // Every blind spot of this eye: combine their distortion and blur, and find the spot
                // that covers this pixel most. With one spot centred on gaze this is the original mask.
                float kW = 6.2831853 / _AMD_WarpWaveDeg;
                float2 warp = 0;
                float wB = 0, cover = 0, contour = 1e4, border = 1e4;
                bool touched = false;
                int best = 0;
                float2 bestCentre = g;
                float bestTh = 0;
                [loop] for (int i = 0; i < AMD_MAX_BLOBS; i++)
                {
                    if (i >= blobCount) break;
                    float4 geom, shapeA, shapeP, fx;
                    Blob(maskLeft, i, geom, shapeA, shapeP, fx);
                    float2 centre = g + geom.xy * D2R;
                    float e = degrees(acos(saturate(dot(normalize(float3(t, 1)), normalize(float3(centre, 1))))));
                    float widest = geom.z * (1 + shapeA.x + shapeA.y + shapeA.z + shapeA.w);
                    if (e > max(fx.y, widest + max(geom.w, fx.x)) + 0.5) continue;   // far from this spot

                    float2 dd = t - centre;
                    float thb = atan2(dd.y, dd.x);
                    float r = Radius(thb, geom.z, shapeA, shapeP);
                    contour = min(contour, abs(e - r));
                    border = min(border, abs(e - (r + fx.x * 0.5)));
                    if (e > max(fx.y, r + geom.w)) continue;   // outside this spot's ring and blur
                    touched = true;

                    // 1. distortion ring: static sine warp, strongest at the edge, none inside the patch
                    float wW = (e >= r - fx.x) ? saturate(1 - (e - r) / geom.w) : 0;
                    float2 dDeg = dd / D2R;
                    warp += fx.z * D2R * wW * float2(sin(kW * dDeg.y), sin(kW * dDeg.x));
                    // 2. blur ring: strongest at the edge, gone by the spot's blur reach
                    wB = max(wB, saturate(1 - (e - r) / max(fx.y - r, 0.01)));
                    // 3. how much this spot's core covers the pixel (soft edge)
                    float a = 1 - smoothstep(r - fx.x * 0.5, r + fx.x * 0.5, e);
                    if (a > cover) { cover = a; best = i; bestCentre = centre; bestTh = thb; }
                }

                // Desktop diagnostic only. Follow the same irregular contours as the mask.
                if (preview && _AMD_PreviewEye > 2.5 && _AMD_PreviewContour > 0.5 && contour < 0.13)
                    return half4(1, 0.06, 0.04, 1);

                if (preview && _AMD_PreviewMaskOverlay > 0.5)
                {
                    float3 overlay = lerp(src, float3(0.42, 0.42, 0.42), cover * 0.65);
                    float outline = 1 - smoothstep(0.08, 0.20, contour);
                    return half4(lerp(overlay, float3(0.9, 0.9, 0.9), outline), 1);
                }

                if (!touched && _AMD_Border <= 0) return half4(src, 1);   // periphery untouched

                float3 col = touched ? Blur(t + warp, wB * _AMD_BlurPeakDeg, P) : src;

                // Scotoma: surround colour + grey tint, soft edge, from the spot covering this pixel
                if (cover > 0)
                {
                    float4 geom, shapeA, shapeP, fx;
                    Blob(maskLeft, best, geom, shapeA, shapeP, fx);
                    float3 fill = lerp(SurroundFill(bestCentre, bestTh, P, geom.z, shapeA, shapeP, fx.w),
                        float3(0.5, 0.5, 0.5), _AMD_GreyMix);
                    col = lerp(col, fill, cover);
                }

                // Optional aid: faint outline of each scotoma border (0 = off)
                float ring = 1 - smoothstep(0.1, 0.35, border);
                col = lerp(col, float3(1, 1, 0.6), ring * _AMD_Border);

                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
