
Shader "Voxel"
{
	Properties
	{
		_MainTex ("Texture", 2D) = "white" {}
		[MaterialToggle] _TextureOn ("Texture On", float) = 1
		[MaterialToggle] _LightingOn ("Lighting On", float) = 1
		[MaterialToggle] _AOOn ("AO On", float) = 1
	}
	SubShader
	{
		Tags { "Queue" = "AlphaTest" "IgnoreProjector"="True" "RenderType"="TransparentCutout" }
		LOD 100
		Lighting Off
		
		Pass {
			CGPROGRAM
			#pragma vertex vertFunction
			#pragma fragment fragFunction
			#pragma target 4.5

			#include "UnityCG.cginc"

			struct appdata
			{
				float4 vertex : POSITION;
				float2 uv : TEXCOORD0;
				float4 color : COLOR;
				// This is the light value on this vertex
				// With x being the sky light and y being the block light
				float2 light : TEXCOORD1;
				// These are 0 or 1 for each side of the block
				// x is side1 y is side2 z is side3
				float3 sides : TEXCOORD2;
				float4 atlasRepeat : TEXCOORD3;
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 uv : TEXCOORD0;
				float4 color : COLOR;
				float4 atlasRepeat : TEXCOORD3;
				// sample float2 light : TEXCOORD1;
				// sample float3 sides : TEXCOORD2;
			};

			sampler2D _MainTex;
			float4 _MainTex_TexelSize;

			float _TextureOn;
			float _LightingOn;
			float _AOOn;
			
			float GlobalLightLevel;
			float minGlobalLightLevel;
			float maxGlobalLightLevel;
			float4 lightColors[256];
			
			float inverseLerp (int a,int b, float t) {
				return (t - a) / (b - a);
			}
			int vertexAO(bool side1, bool side2, bool corner)
			{
				if(side1 && side2)
				{
					return 0;
				}
				return (3 - (side1+side2+corner));
			}

			float AOToOcclusion(int ao)
			{
				if(ao == 0)
				{
					return 0.5;
				}
				if(ao == 1)
				{
					return 0.75;
				}
				if(ao == 2)
				{
					return 0.8;
				}
				if(ao == 3)
				{
					return 1;
				}
				return 0;
			}

			v2f vertFunction (appdata v)
			{
				v2f o;

				o.vertex = UnityObjectToClipPos(v.vertex);
				o.uv = v.uv;
				o.atlasRepeat = v.atlasRepeat;
				// o.light = v.light;
				// o.sides = v.sides;

				v.color = float4(1,1,1,1);
				if(_LightingOn)
				{
					float4 lightColor = lightColors[(round(v.light.x) * 16 + round(v.light.y))];
					v.color *= lightColor;
				}

				if(_AOOn)
				{
					v.color *= AOToOcclusion(vertexAO(v.sides.x, v.sides.y, v.sides.z));
				}
				
				o.color = v.color;
				return o;
			}

			fixed4 fragFunction (v2f i) : SV_Target
			{
				fixed4 col;
				if(_TextureOn)
				{
					float2 uv = i.uv;
					if (i.atlasRepeat.x > 0)
					{
						float2 tileSize = i.atlasRepeat.xy;
						float2 inset = min(_MainTex_TexelSize.xy * 0.5, tileSize * 0.5);
						uv += clamp(frac(i.atlasRepeat.zw) * tileSize, inset, tileSize - inset);
					}
					col = tex2D(_MainTex, uv);
				} else
				{
					col = fixed4(1,1,1,1);
				}
				
				clip(col.a -1);

				col *= i.color;
				
				return col;
			}



			ENDCG
		}
	}
}
