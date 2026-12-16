// Carte d'ombre du flux : le vaisseau vu depuis l'amont, en projection
// orthographique. Chaque texel garde la distance, en metres le long du flux,
// de la premiere surface que l'air rencontre. L'overlay de brulure la relit
// (LosketBurnOverlay.cginc, FlowShadow) pour laisser propre ce qui est a
// l'abri d'une autre piece.
//
// Le C# (LosketFlowShadow) dessine les maillages un a un dans une texture
// flottante, par un CommandBuffer, sans camera.
//
// Rien ici ne depend des conventions de projection d'Unity :
//  - la position ecran est ecrite a la main depuis _LosketFlowFromWorld
//    (monde -> xy de la carte en 0..1, z = metres vers l'aval) ;
//  - pas de tampon de profondeur : le fondu "Min" garde la plus petite
//    distance, ce qui evite la question du Z inverse de Direct3D 11 ;
//  - seul le sens vertical d'une texture de rendu differe entre Direct3D et
//    OpenGL, corrige par UNITY_UV_STARTS_AT_TOP pour que l'overlay lise
//    partout v = y de la carte.
Shader "Hidden/Losket/FX/FlowDepth"
{
	SubShader
	{
		Pass
		{
			Cull Off
			ZTest Always
			ZWrite Off
			BlendOp Min
			Blend One One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			float4x4 _LosketFlowFromWorld;

			struct v2f
			{
				float4 pos : SV_POSITION;
				float depth : TEXCOORD0;
			};

			v2f vert(float4 vertex : POSITION)
			{
				v2f o;
				float3 f = mul(_LosketFlowFromWorld, mul(unity_ObjectToWorld, vertex)).xyz;
				o.pos = float4(f.xy * 2.0 - 1.0, 0.5, 1.0);
				#if UNITY_UV_STARTS_AT_TOP
				o.pos.y = -o.pos.y;
				#endif
				o.depth = f.z;
				return o;
			}

			float4 frag(v2f i) : SV_Target
			{
				return float4(i.depth, i.depth, i.depth, i.depth);
			}
			ENDCG
		}
	}

	FallBack Off
}
