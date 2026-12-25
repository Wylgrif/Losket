using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Pont vers Procedural Tiled Heatshield (dossier GameData/AblatorDecals),
	/// le mod qui pose de vraies tuiles en relief sur les coques.
	///
	/// Ce mod a son propre aspect de rentree : une teinte qui gagne les tuiles
	/// a mesure que l'ablateur se consomme, et des trainees plaquees dessus
	/// (ModuleAblativeDecal.ApplyChar). Quand le reglage "Tuiles de Procedural
	/// Tiled Heatshield" est coche, Losket prend sa place :
	///  - les trainees du mod ne sont plus dessinees et ses tuiles gardent leur
	///    teinte neuve ; rien d'autre n'est touche : l'ablateur, la protection
	///    thermique, la lueur des tuiles chaudes et la perte de tuiles restent
	///    ceux du mod ;
	///  - les tuiles portent les marques de Losket, et c'est la piece "tuiles"
	///    elle-meme qui les porte : son "Affecte par", sa dose de brulure, son
	///    preregle (Tuiles par defaut), son nettoyage. La piece couverte, sous
	///    laquelle le mod accroche ses tuiles en vol, garde ses propres
	///    reglages pour sa propre coque. Les joints viennent de la geometrie
	///    (LosketTileChart).
	///
	/// Le mod est facultatif et n'offre pas d'interface pour cela : tout passe
	/// par reflexion, dont un membre prive (la liste des maillages de tuiles
	/// d'une piece). Si une version future le renomme, les tuiles reviennent
	/// au rig de la piece couverte et la brulure du mod n'est plus coupee, avec
	/// une ligne au journal. Verifie sur les versions 1.12.1 et 2.0.0.
	/// </summary>
	internal static class LosketTiledShield
	{
		/// <summary>Module de la piece "tuiles" du mod.</summary>
		public const string DecalModule = "ModuleAblativeDecal";
		private const string FinishModule = "ModuleAblativeDecalFinish";
		private const string StreaksName = "AblativeDecalStreaks";
		private const string CrossStreaksName = "AblativeDecalCrossStreaks";

		private static bool resolved;
		private static Type moduleType;
		private static Type markerType;
		private static FieldInfo hostsField;
		private static PropertyInfo hostGo;
		private static PropertyInfo hostMaterials;
		private static FieldInfo markerOwner;
		private static PropertyInfo hostBins;
		private static PropertyInfo hostCarbonBins;
		private static PropertyInfo hostCarbonClassic;

		private static readonly int ColorId = Shader.PropertyToID("_Color");
		private static readonly int SpecColorId = Shader.PropertyToID("_SpecColor");
		private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
		private static readonly int GlossMapScaleId = Shader.PropertyToID("_GlossMapScale");
		private static readonly int MetalId = Shader.PropertyToID("_Metal");

		/// <summary>Vrai si le mod est installe.</summary>
		public static bool Installed
		{
			get
			{
				Resolve();
				return moduleType != null;
			}
		}

		/// <summary>Vrai si le mod est installe et que le joueur laisse Losket
		/// marquer ses tuiles.</summary>
		public static bool Active
		{
			get { return Installed && LosketSettings.TiledShield(); }
		}

		private static void Resolve()
		{
			if (resolved) {
				return;
			}
			resolved = true;
			const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			foreach (var loaded in AssemblyLoader.loadedAssemblies) {
				if (loaded.assembly == null) {
					continue;
				}
				var type = loaded.assembly.GetType("AblatorDecals." + DecalModule, false);
				if (type == null) {
					continue;
				}
				moduleType = type;
				markerType = loaded.assembly.GetType("AblatorDecals.AblativeDecalTilesMarker", false);
				hostsField = type.GetField("hosts", any);
				var hostType = loaded.assembly.GetType("AblatorDecals.TileHost", false);
				hostGo = hostType != null ? hostType.GetProperty("Go", any) : null;
				hostMaterials = hostType != null ? hostType.GetProperty("Materials", any) : null;
				markerOwner = markerType != null ? markerType.GetField("owner", any) : null;
				hostBins = hostType != null ? hostType.GetProperty("BinCount", any) : null;
				// Absents de la version 1.12.1 : pas de tuiles carbone.
				hostCarbonBins = hostType != null ? hostType.GetProperty("CarbonBinCount", any) : null;
				hostCarbonClassic = hostType != null ? hostType.GetProperty("CarbonClassic", any) : null;
				break;
			}
			if (moduleType == null) {
				return;
			}
			LosketBootstrap.Log("Procedural Tiled Heatshield present : " +
				(DecalDriven
					? "ses tuiles sont brulees par leur propre piece"
					: "maillages de tuiles introuvables (interface changee), elles suivent la piece couverte") + ", " +
				(hostsField != null && hostGo != null && hostMaterials != null
					? "sa brulure peut etre remplacee"
					: "sa brulure ne peut pas etre coupee (interface changee)") +
				(markerOwner != null && hostBins != null
					? "" : ", decoupage des maillages suppose (interface changee)"));
		}

		/// <summary>
		/// Decoupage d'un maillage de tuiles du mod en sous-maillages
		/// (TileHost.MakeMesh), dans l'ordre : Bins groupes de tuiles, les
		/// joints, le dos, puis depuis la version 2.0.0 Carbon groupes de
		/// tuiles carbone et, en vol seulement, une nappe de lueur qui REPREND
		/// tous les triangles des tuiles et des joints. La nappe n'est pas une
		/// surface : comptee avec le reste, elle double chaque triangle (plus
		/// aucune arete de bord, donc plus de joints dans la carte) et fait
		/// dessiner chaque overlay deux fois.
		/// </summary>
		public struct TileLayout
		{
			public int Bins;
			public int Carbon;
			/// <summary>Sous-maillages a couvrir : tous sauf la nappe de lueur,
			/// qui est toujours la derniere.</summary>
			public int Surface;
			/// <summary>Faux si le mod n'a pas (encore) ce maillage dans sa
			/// liste : decoupage suppose, a relire plus tard.</summary>
			public bool Known;
		}

		/// <summary>Decoupage du maillage de tuiles porte par ce renderer. Lu
		/// par reflexion : a garder par maillage, pas a relire a chaque image.</summary>
		public static TileLayout LayoutOf(Renderer renderer, Mesh mesh)
		{
			Resolve();
			var count = mesh != null ? mesh.subMeshCount : 0;
			// Repli : le decoupage de la version 1.12.1, joints et dos en dernier.
			var layout = new TileLayout { Bins = count > 2 ? count - 2 : count, Surface = count };
			if (renderer == null || markerOwner == null || hostsField == null || hostGo == null || hostBins == null) {
				layout.Known = true;   // rien de mieux a attendre
				return layout;
			}
			var marker = renderer.GetComponent(markerType);
			var owner = marker != null ? markerOwner.GetValue(marker) as PartModule : null;
			var hosts = owner != null && moduleType.IsInstanceOfType(owner)
				? hostsField.GetValue(owner) as IList : null;
			if (hosts == null) {
				return layout;
			}
			for (var i = 0; i < hosts.Count; i++) {
				var host = hosts[i];
				if (host == null || hostGo.GetValue(host, null) as GameObject != renderer.gameObject) {
					continue;
				}
				int bins, carbon;
				CountsOf(host, out bins, out carbon);
				layout.Known = true;
				if (bins + 2 + carbon <= count) {
					layout.Bins = bins;
					layout.Carbon = carbon;
					layout.Surface = bins + 2 + carbon;
				}
				break;
			}
			return layout;
		}

		private static void CountsOf(object host, out int bins, out int carbon)
		{
			bins = (int)hostBins.GetValue(host, null);
			carbon = hostCarbonBins != null ? (int)hostCarbonBins.GetValue(host, null) : 0;
		}

		/// <summary>Module "tuiles" du mod sur cette piece, null sinon.</summary>
		public static PartModule DecalOf(Part part)
		{
			return Installed && part != null && part.Modules != null && part.Modules.Contains(DecalModule)
				? part.Modules[DecalModule] : null;
		}

		/// <summary>Vrai si le renderer est un maillage de tuiles du mod.</summary>
		public static bool IsTileRenderer(Renderer renderer)
		{
			Resolve();
			return markerType != null && renderer != null && renderer.GetComponent(markerType) != null;
		}

		/// <summary>
		/// Vrai si le renderer est une trainee du mod : un maillage plaque a
		/// 4 mm au-dessus des tuiles, accroche sous elles, dont la texture porte
		/// le dessin en transparence. Ce n'est pas une surface. Jusqu'a la
		/// version 1.12.1 sa file de rendu (3001) suffisait a l'ecarter ; la
		/// 2.0.0 l'a passee a 2499, et Losket y deposait la suie de la piece
		/// couverte, decoupee selon ce dessin : des barres noires sur les
		/// tuiles, visibles meme quand la trainee elle-meme etait cachee.
		/// </summary>
		public static bool IsStreakRenderer(Renderer renderer)
		{
			Resolve();
			if (moduleType == null || renderer == null) {
				return false;
			}
			var parent = renderer.transform.parent;
			if (markerType != null && parent != null && parent.GetComponent(markerType) != null) {
				return true;
			}
			var name = renderer.name;
			return name == StreaksName || name == CrossStreaksName;
		}

		/// <summary>Vrai si l'on sait retrouver les maillages de tuiles d'une
		/// piece "tuiles" : c'est alors elle qui les brule, et le rig de brulure
		/// des autres pieces les saute (LosketOverlayRig).</summary>
		public static bool DecalDriven
		{
			get
			{
				Resolve();
				return markerType != null && hostsField != null && hostGo != null;
			}
		}

		/// <summary>
		/// Maillages de tuiles poses par une piece "tuiles", ou qu'ils soient
		/// accroches : sous elle dans l'editeur, sous les pieces couvertes en
		/// vol. Dans l'ordre du mod, stable d'une image a l'autre.
		/// </summary>
		public static void CollectTiles(PartModule decal, List<Renderer> result)
		{
			result.Clear();
			if (decal == null || !DecalDriven) {
				return;
			}
			var hosts = hostsField.GetValue(decal) as IList;
			if (hosts == null) {
				return;
			}
			for (var i = 0; i < hosts.Count; i++) {
				var host = hosts[i];
				var go = host != null ? hostGo.GetValue(host, null) as GameObject : null;
				if (go == null || !go.activeInHierarchy) {
					continue;
				}
				var renderer = go.GetComponent<MeshRenderer>();
				var filter = go.GetComponent<MeshFilter>();
				if (renderer != null && filter != null && filter.sharedMesh != null) {
					result.Add(renderer);
				}
			}
		}

		/// <summary>Ce que Losket retient d'une piece "tuiles" pour remplacer
		/// sa brulure. Garde par le ModuleLosketBurn de cette piece.</summary>
		public sealed class DecalState
		{
			/// <summary>Teinte des tuiles neuves, telle que le mod la pose ; les
			/// tuiles carbone (2.0.0) ont la leur.</summary>
			public FreshTint Tile;
			public FreshTint Carbon;
			public Color Spec;
			public bool Suppressed;
			public int Tick;
			public bool Warned;
		}

		public struct FreshTint
		{
			public Color Color;
			public bool Known;
		}

		/// <summary>
		/// A appeler a chaque image pour une piece "tuiles" : coupe (ou rend)
		/// l'aspect de rentree du mod. Le mod repose ses teintes dans son
		/// Update chaque fois que l'ablateur a bouge ; on passe apres lui, en
		/// LateUpdate, avant le rendu.
		/// </summary>
		public static void Drive(PartModule decal, DecalState state, bool suppress)
		{
			if (decal == null || hostsField == null || hostGo == null || hostMaterials == null) {
				return;
			}
			if (!suppress && !state.Suppressed) {
				return;
			}
			try {
				var hosts = hostsField.GetValue(decal) as IList;
				if (hosts == null) {
					return;
				}
				if (suppress && !state.Suppressed) {
					state.Spec = SpecOf(decal);
				}
				// Les trainees naissent a la premiere brulure du mod : on les
				// cherche de temps en temps, pas a chaque image.
				var streaks = suppress != state.Suppressed || (state.Tick++ & 15) == 0;
				for (var i = 0; i < hosts.Count; i++) {
					var host = hosts[i];
					var go = host != null ? hostGo.GetValue(host, null) as GameObject : null;
					if (go == null) {
						continue;
					}
					if (streaks) {
						Hide(go.transform, StreaksName, suppress);
						Hide(go.transform, CrossStreaksName, suppress);
					}
					if (suppress) {
						ResetTints(decal, host, state);
					}
				}
				if (suppress != state.Suppressed) {
					state.Suppressed = suppress;
					// Le curseur "vieillissement" du mod regle la brulure qu'on
					// vient de couper : il n'a plus d'effet, on le retire du menu.
					var weathering = decal.Fields["weathering"];
					if (weathering != null) {
						weathering.guiActiveEditor = !suppress;
					}
				}
			} catch (Exception e) {
				if (!state.Warned) {
					state.Warned = true;
					LosketBootstrap.LogWarning("brulure de Procedural Tiled Heatshield non coupee sur " +
						(decal.part != null && decal.part.partInfo != null ? decal.part.partInfo.name : "?") +
						" : " + e.GetType().Name + " " + e.Message);
				}
			}
		}

		/// <summary>forceRenderingOff et non enabled : le mod pilote enabled a
		/// chaque passage, il ne touche jamais a l'autre.</summary>
		private static void Hide(Transform host, string child, bool hide)
		{
			var t = host.Find(child);
			var r = t != null ? t.GetComponent<Renderer>() : null;
			if (r != null && r.forceRenderingOff != hide) {
				r.forceRenderingOff = hide;
			}
		}

		/// <summary>
		/// Rend aux tuiles leur etat neuf. Le mod (TileHost.SetBinChar) tire
		/// _Color vers une teinte de brulure et baisse le lissage, le metal et
		/// le speculaire a proportion de l'ablateur consomme. Les joints, le dos
		/// et la nappe de lueur ne sont jamais teintes : on n'y touche pas
		/// (TileLayout pour l'ordre des materiaux).
		/// </summary>
		private static void ResetTints(PartModule decal, object host, DecalState state)
		{
			var materials = hostMaterials.GetValue(host, null) as Material[];
			if (materials == null) {
				return;
			}
			int bins = materials.Length - 2, carbon = 0;
			if (hostBins != null) {
				CountsOf(host, out bins, out carbon);
			}
			ResetTint(decal, materials, 0, bins, state.Spec, ref state.Tile, false);
			if (carbon > 0) {
				// Style "classique" : les memes tuiles que le reste, meme teinte.
				var classic = hostCarbonClassic != null && (bool)hostCarbonClassic.GetValue(host, null);
				if (classic) {
					ResetTint(decal, materials, bins + 2, carbon, state.Spec, ref state.Tile, false);
				} else {
					ResetTint(decal, materials, bins + 2, carbon, state.Spec, ref state.Carbon, true);
				}
			}
		}

		private static void ResetTint(PartModule decal, Material[] materials, int first, int count,
			Color spec, ref FreshTint tint, bool carbon)
		{
			var end = Mathf.Min(first + count, materials.Length);
			for (var k = first; k < end; k++) {
				var m = materials[k];
				if (m == null) {
					continue;
				}
				// Lissage a 1 : c'est le mod qui vient de poser une tuile
				// neuve (ou nous, a l'image d'avant). Sa teinte fait foi : elle
				// corrige la valeur de repli si le mod a change ses couleurs.
				var graded = m.HasProperty(SmoothnessId) || m.HasProperty(GlossMapScaleId);
				var fresh = graded &&
					(!m.HasProperty(SmoothnessId) || m.GetFloat(SmoothnessId) > 0.999f) &&
					(!m.HasProperty(GlossMapScaleId) || m.GetFloat(GlossMapScaleId) > 0.999f);
				if (fresh) {
					if (m.HasProperty(ColorId)) {
						tint.Color = m.GetColor(ColorId);
						tint.Known = true;
					}
					continue;
				}
				if (!tint.Known) {
					tint.Color = FallbackTint(decal, m, carbon);
					tint.Known = true;
				}
				if (m.HasProperty(ColorId) && m.GetColor(ColorId) != tint.Color) {
					m.SetColor(ColorId, tint.Color);
				}
				if (m.HasProperty(SpecColorId) && m.GetColor(SpecColorId) != spec) {
					m.SetColor(SpecColorId, spec);
				}
				if (m.HasProperty(SmoothnessId)) {
					m.SetFloat(SmoothnessId, 1f);
				}
				if (m.HasProperty(GlossMapScaleId)) {
					m.SetFloat(GlossMapScaleId, 1f);
				}
				if (m.HasProperty(MetalId) && m.GetFloat(MetalId) < 0.999f) {
					m.SetFloat(MetalId, 1f);
				}
			}
		}

		/// <summary>Speculaire des tuiles neuves : le champ specColor du module
		/// (shaders KSP ; les shaders PBR n'ont pas cette propriete).</summary>
		private static Color SpecOf(PartModule decal)
		{
			var field = decal.Fields["specColor"];
			var value = field != null ? field.GetValue(decal) : null;
			if (value is Vector3) {
				var v = (Vector3)value;
				return new Color(v.x, v.y, v.z);
			}
			return new Color(0.25f, 0.25f, 0.25f);
		}

		/// <summary>
		/// Teinte des tuiles neuves quand on ne l'a pas encore vue (vaisseau
		/// recharge deja brule) : les valeurs de ModuleAblativeDecal.ApplyChar
		/// en versions 1.12.1 et 2.0.0, selon la finition, le motif et le
		/// shader. Blanc hors des shaders PBR et pour les finitions claires.
		/// </summary>
		private static Color FallbackTint(PartModule decal, Material m, bool carbon)
		{
			var shader = m.shader != null ? m.shader.name : "";
			if (shader.StartsWith("KSP/Emissive", StringComparison.Ordinal) ||
			    shader.StartsWith("KSP/Diffuse", StringComparison.Ordinal)) {
				return Color.white;
			}
			if (carbon) {
				var pattern = Text(decal, "pattern");
				return string.Equals(pattern, "Square", StringComparison.OrdinalIgnoreCase) ||
				       string.Equals(pattern, "Brick", StringComparison.OrdinalIgnoreCase)
					? new Color(0.82f, 0.82f, 0.81f) : new Color(0.76f, 0.78f, 0.82f);
			}
			var finish = Text(decal.part != null && decal.part.Modules.Contains(FinishModule)
				? decal.part.Modules[FinishModule] : null, "finish");
			if (string.Equals(finish, "Black", StringComparison.OrdinalIgnoreCase)) {
				return string.Equals(Text(decal, "pattern"), "Square", StringComparison.OrdinalIgnoreCase)
					? new Color(0.56f, 0.57f, 0.59f) : new Color(0.42f, 0.43f, 0.45f);
			}
			if (string.Equals(finish, "Ceramic", StringComparison.OrdinalIgnoreCase)) {
				return new Color(0.48f, 0.49f, 0.52f);
			}
			return Color.white;
		}

		private static string Text(PartModule module, string fieldName)
		{
			var field = module != null ? module.Fields[fieldName] : null;
			return field != null ? field.GetValue(module) as string : null;
		}
	}
}
