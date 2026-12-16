using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Losket
{
	/// <summary>
	/// Ombre de brulure : ce qu'une piece abrite du flux reste propre, a sa
	/// silhouette (un aileron sur la coque, un etage derriere son bouclier).
	///
	/// Meme principe que l'ombre d'une lampe. Le vaisseau est dessine vu depuis
	/// l'amont, en projection orthographique, dans une texture qui garde par
	/// texel la distance de la premiere surface que l'air rencontre
	/// (Hidden/Losket/FX/FlowDepth). Le shader d'overlay la relit : un pixel plus
	/// loin que cette surface est derriere quelque chose (FlowShadow dans
	/// LosketBurnOverlay.cginc, qui explique comment l'ombre portee est
	/// separee de l'ombre propre d'une piece).
	///
	/// La carte est definie dans l'espace motif (le repere du vaisseau), pas
	/// en espace monde : c'est ce qui permettra de la figer en vol.
	///
	/// Cette classe tient la carte de l'APERCU de l'editeur, refaite en continu
	/// sur le vaisseau tel qu'il est (LosketPreviewWindow). En vol, un depot ne
	/// doit jamais dependre de l'etat courant du vaisseau : la carte est
	/// capturee au plus fort de la rentree puis figee, voir LosketFlightShadow.
	/// </summary>
	public static class LosketFlowShadow
	{
		public const string DepthShaderName = "Hidden/Losket/FX/FlowDepth";

		/// <summary>Cote de la carte, en texels. 2048 : 1,5 cm par texel sur un
		/// vaisseau de 30 m, 16 Mo en flottants 32 bits.</summary>
		private const int Size = 2048;

		private static RenderTexture map;
		private static Material depthMaterial;
		private static CommandBuffer buffer;
		private static bool missingLogged;

		private static readonly List<Renderer> casters = new List<Renderer>();
		private static readonly List<Renderer> scratch = new List<Renderer>();
		private static readonly List<Renderer> rejected = new List<Renderer>();
		private static int rejectedLogged;

		/// <summary>Nomme dans le journal les maillages ecartes du cadrage de la
		/// carte parce que leur boite englobante sort du vaisseau.</summary>
		public static void LogRejected(List<Renderer> list, string context)
		{
			for (var i = 0; i < list.Count && i < 8; i++) {
				var r = list[i];
				if (r == null) {
					continue;
				}
				var owner = r.GetComponentInParent<Part>();
				var b = r.bounds;
				var material = r.sharedMaterial;
				LosketBootstrap.LogWarning("ombre de brulure (" + context + ") : maillage '" + r.name +
					"' de " + (owner != null ? owner.partInfo != null ? owner.partInfo.name : owner.name : "?") +
					" ecarte de la carte, boite englobante de " + b.size.x.ToString("0.0") + " x " +
					b.size.y.ToString("0.0") + " x " + b.size.z.ToString("0.0") + " m (" + r.GetType().Name +
					", shader " + (material != null && material.shader != null ? material.shader.name : "?") + ")");
			}
			if (list.Count > 8) {
				LosketBootstrap.LogWarning("ombre de brulure (" + context + ") : et " + (list.Count - 8) +
					" autre(s) maillage(s) ecarte(s)");
			}
		}
		private static float nextCensus;
		private static int censusParts = -1;
		private static float nextRender;
		private static Vector3 renderedDir;

		/// <summary>Vrai quand la carte est rendue : les overlays peuvent la
		/// lire (Map, FromPattern, Extent).</summary>
		public static bool Ready { get; private set; }

		/// <summary>La carte de l'apercu, en flottants.</summary>
		public static Texture Map { get { return map; } }
		/// <summary>Repere de la racine (l'espace motif de l'apercu) -> carte.</summary>
		public static Matrix4x4 FromPattern { get; private set; }
		/// <summary>Etendue de la carte, voir BurnParams.ShadowExtent.</summary>
		public static Vector4 Extent { get; private set; }

		/// <summary>Nombre de maillages dessines dans la carte au dernier rendu.</summary>
		public static int CasterCount { get; private set; }

		/// <summary>
		/// Tient la carte a jour pour le vaisseau de l'editeur et le vent de
		/// l'apercu. A appeler a chaque frame tant que l'apercu est allume,
		/// avant que les pieces ne poussent leurs parametres (LateUpdate).
		/// La carte est refaite des que le vent tourne ou que le nombre de
		/// pieces change, et cinq fois par seconde sinon (piece deplacee,
		/// panneau qui se deploie).
		/// </summary>
		public static void RefreshEditor()
		{
			var root = LosketPreview.Root;
			var ship = EditorLogic.fetch != null ? EditorLogic.fetch.ship : null;
			if (root == null || ship == null || !EnsureResources()) {
				Ready = false;
				return;
			}

			var now = Time.realtimeSinceStartup;
			var parts = ship.parts;
			if (now >= nextCensus || parts.Count != censusParts) {
				nextCensus = now + 0.5f;
				censusParts = parts.Count;
				casters.Clear();
				for (var i = 0; i < parts.Count; i++) {
					if (parts[i] == null) {
						continue;
					}
					// Les memes maillages que ceux qui recoivent un overlay :
					// des coques, pas des effets ni des transparents.
					LosketOverlayRig.CollectEligible(parts[i], scratch);
					casters.AddRange(scratch);
				}
				scratch.Clear();
				nextRender = 0f;
			}

			var dir = LosketPreview.Direction(root);
			if (now < nextRender && dir == renderedDir && Ready) {
				return;
			}
			nextRender = now + 0.2f;
			renderedDir = dir;
			Matrix4x4 fromPattern;
			Vector4 extent;
			int drawn;
			var reach = 0f;
			for (var i = 0; i < parts.Count; i++) {
				if (parts[i] != null) {
					reach = Mathf.Max(reach, (parts[i].transform.position - root.position).magnitude);
				}
			}
			Ready = LosketFlowMap.Render(map, depthMaterial, buffer, casters,
				root.position, root.rotation, dir, reach + LosketFlowMap.PartReach, rejected,
				out fromPattern, out extent, out drawn);
			if (rejected.Count != rejectedLogged) {
				rejectedLogged = rejected.Count;
				LogRejected(rejected, "apercu");
			}
			rejected.Clear();
			CasterCount = drawn;
			FromPattern = fromPattern;
			Extent = extent;
		}

		/// <summary>Materiau du shader de profondeur du flux, null si le bundle
		/// ne l'a pas ou si le GPU n'en veut pas (journalise une fois).</summary>
		public static Material DepthMaterial()
		{
			if (depthMaterial == null) {
				var shader = LosketBootstrap.GetShader(DepthShaderName);
				if (shader == null || !shader.isSupported) {
					if (!missingLogged) {
						missingLogged = true;
						LosketBootstrap.LogWarning("ombre de brulure indisponible : le shader " +
							DepthShaderName + (shader == null
								? " n'est pas dans le bundle (bundle a recompiler)"
								: " n'est pas supporte par ce GPU"));
					}
					return null;
				}
				depthMaterial = new Material(shader);
			}
			return depthMaterial;
		}

		private static bool EnsureResources()
		{
			if (DepthMaterial() == null) {
				return false;
			}
			if (buffer == null) {
				buffer = new CommandBuffer { name = "Losket flow depth" };
			}
			if (map == null) {
				// Flottants 32 bits ; a defaut 16 bits, precis au demi-centimetre
				// a dix metres.
				var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat)
					? RenderTextureFormat.RFloat : RenderTextureFormat.RHalf;
				map = new RenderTexture(Size, Size, 0, format, RenderTextureReadWrite.Linear) {
					name = "LosketFlowDepth",
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp,
					useMipMap = false,
				};
				LosketBootstrap.Log("ombre de brulure : carte " + Size + " x " + Size + " en " + format);
			}
			if (!map.IsCreated()) {
				map.Create();
				nextRender = 0f;
				Ready = false;
			}
			return true;
		}

		/// <summary>Rend la carte : l'apercu s'eteint.</summary>
		public static void Release()
		{
			Ready = false;
			casters.Clear();
			censusParts = -1;
			if (map != null) {
				map.Release();
				Object.Destroy(map);
				map = null;
			}
		}
	}
}
