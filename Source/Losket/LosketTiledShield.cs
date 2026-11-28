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
	/// une ligne au journal. Verifie sur la version 1.12.1.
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
					: "sa brulure ne peut pas etre coupee (interface changee)"));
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
			/// <summary>Teinte des tuiles neuves, telle que le mod la pose.</summary>
			public Color Tint;
			public bool TintKnown;
			public Color Spec;
			public bool Suppressed;
			public int Tick;
			public bool Warned;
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
						ResetTint(decal, hostMaterials.GetValue(host, null) as Material[], state);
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
		/// le speculaire a proportion de l'ablateur consomme. Les deux derniers
		/// materiaux d'un maillage sont ses joints et son dos : jamais teintes.
		/// </summary>
		private static void ResetTint(PartModule decal, Material[] materials, DecalState state)
		{
			if (materials == null) {
				return;
			}
			for (var k = 0; k < materials.Length - 2; k++) {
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
						state.Tint = m.GetColor(ColorId);
						state.TintKnown = true;
					}
					continue;
				}
				if (!state.TintKnown) {
					state.Tint = FallbackTint(decal, m);
					state.TintKnown = true;
				}
				if (m.HasProperty(ColorId) && m.GetColor(ColorId) != state.Tint) {
					m.SetColor(ColorId, state.Tint);
				}
				if (m.HasProperty(SpecColorId) && m.GetColor(SpecColorId) != state.Spec) {
					m.SetColor(SpecColorId, state.Spec);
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
		/// en version 1.12.1, selon la finition, le motif et le shader. Blanc
		/// hors des shaders PBR et pour les finitions claires.
		/// </summary>
		private static Color FallbackTint(PartModule decal, Material m)
		{
			var shader = m.shader != null ? m.shader.name : "";
			if (shader.StartsWith("KSP/Emissive", StringComparison.Ordinal) ||
			    shader.StartsWith("KSP/Diffuse", StringComparison.Ordinal)) {
				return Color.white;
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
