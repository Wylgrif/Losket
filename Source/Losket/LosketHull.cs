using System.Collections.Generic;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Repere de coque d'un vaisseau de tuiles : ou est la pointe du nez, dans
	/// quelle direction, et quel rayon a la coque. C'est ce qui permet au shader
	/// (LeeFilm) de poser le film d'oxyde de l'inox sur le dos du nez, la ou il
	/// est sur le vrai Starship, et nulle part ailleurs.
	/// </summary>
	public struct LosketHull
	{
		public bool Known;
		/// <summary>Point de l'axe de la coque a hauteur de la pointe.</summary>
		public Vector3 Tip;
		/// <summary>Axe de la coque, unitaire, vers le nez.</summary>
		public Vector3 Axis;
		public float Radius;

		/// <summary>Plus grande demi-taille credible d'un maillage de coque, et
		/// plus grand rayon credible (m). Au-dela ce n'est pas un vaisseau.</summary>
		public const float MaxSize = 100f;

		private static readonly List<Renderer> scratch = new List<Renderer>();
		private static readonly HashSet<Mesh> modelMeshes = new HashSet<Mesh>();
		private static readonly HashSet<string> reported = new HashSet<string>();

		/// <summary>Le meme repere, vu a travers une transformation rigide.</summary>
		public LosketHull In(Matrix4x4 m)
		{
			return new LosketHull {
				Known = Known,
				Tip = m.MultiplyPoint3x4(Tip),
				Axis = m.MultiplyVector(Axis).normalized,
				Radius = Radius,
			};
		}

		/// <summary>
		/// Mesure la coque, en espace monde, sur les seules pieces au motif
		/// Tuiles : un booster, une tour ou un vaisseau amarre d'un autre style
		/// ne deplacent pas le nez. Le plus gros maillage (un anneau de la coque)
		/// donne l'axe et le rayon ; l'orientation est celle de sa piece, dont le
		/// haut regarde le nez par convention de KSP. La pointe est le point le
		/// plus avance de toutes ces pieces. Aucun nom de piece n'est lu.
		/// Inconnue s'il n'y a pas de telle piece.
		///
		/// Seuls comptent les maillages du MODELE de la piece, ceux de son
		/// prefab : ce qu'un autre mod accroche au vaisseau en vol se retrouve
		/// sous la piece racine, et un seul de ces objets a donne une coque de
		/// 8530 m de rayon (vol du 2026-12-16). Une piece qui n'en montre aucun
		/// (Procedural Parts, maillages dupliques par un autre mod) compte avec
		/// tous ses maillages de taille credible.
		/// </summary>
		public static LosketHull Measure(List<Part> parts)
		{
			var hull = new LosketHull();
			var biggest = 0f;
			var centre = Vector3.zero;
			for (var pass = 0; pass < 2; pass++) {
				var front = float.MinValue;
				for (var i = 0; i < parts.Count; i++) {
					var part = parts[i];
					var module = part != null ? part.FindModuleImplementing<ModuleLosketBurn>() : null;
					if (module == null || !module.CarriesTiles) {
						continue;
					}
					var frame = part.transform;
					LosketOverlayRig.CollectEligible(part, scratch, true);
					var modelOnly = CollectModelMeshes(part);
					for (var k = 0; k < scratch.Count; k++) {
						Vector3 c, x, y, z;
						if (!LosketOverlayRig.WorldBox(scratch[k], out c, out x, out y, out z)) {
							continue;
						}
						if (Mathf.Max(x.magnitude, Mathf.Max(y.magnitude, z.magnitude)) > MaxSize) {
							Report(part, scratch[k], x, y, z);
							continue;
						}
						if (modelOnly &&
						    !modelMeshes.Contains(LosketOverlayRig.SourceMesh(scratch[k]))) {
							continue;
						}
						if (pass == 0) {
							// Demi-tailles de la boite dans les axes de la piece.
							var a = Reach(frame.right, x, y, z);
							var b = Reach(frame.up, x, y, z);
							var d = Reach(frame.forward, x, y, z);
							if (a * b * d > biggest) {
								biggest = a * b * d;
								centre = c;
								hull.Axis = frame.up;
								hull.Radius = Mathf.Max(a, d);
							}
						} else {
							front = Mathf.Max(front,
								Vector3.Dot(c - centre, hull.Axis) + Reach(hull.Axis, x, y, z));
						}
					}
				}
				if (biggest <= 0f) {
					return hull;
				}
				if (pass == 1) {
					hull.Tip = centre + hull.Axis * front;
					hull.Known = true;
				}
			}
			scratch.Clear();
			modelMeshes.Clear();
			return hull;
		}

		/// <summary>Maillages du modele d'origine de la piece. Faux si aucun des
		/// maillages recenses (scratch) n'en vient.</summary>
		private static bool CollectModelMeshes(Part part)
		{
			modelMeshes.Clear();
			var prefab = part.partInfo != null ? part.partInfo.partPrefab : null;
			if (prefab == null) {
				return false;
			}
			foreach (var r in prefab.GetComponentsInChildren<Renderer>(true)) {
				var mesh = LosketOverlayRig.SourceMesh(r);
				if (mesh != null) {
					modelMeshes.Add(mesh);
				}
			}
			for (var i = 0; i < scratch.Count; i++) {
				if (modelMeshes.Contains(LosketOverlayRig.SourceMesh(scratch[i]))) {
					return true;
				}
			}
			return false;
		}

		/// <summary>Nomme une fois dans le journal un objet geant accroche a une
		/// piece : il n'est pas du vaisseau, et on veut savoir a qui il est.</summary>
		private static void Report(Part part, Renderer r, Vector3 x, Vector3 y, Vector3 z)
		{
			var path = r.name;
			for (var t = r.transform.parent; t != null && t != part.transform; t = t.parent) {
				path = t.name + "/" + path;
			}
			if (!reported.Add(path)) {
				return;
			}
			var m = r.sharedMaterial;
			LosketBootstrap.Log("objet geant sous " + part.name + ", ignore pour mesurer la coque : '" +
				path + "' (" + (2f * x.magnitude).ToString("0") + " x " +
				(2f * y.magnitude).ToString("0") + " x " + (2f * z.magnitude).ToString("0") +
				" m, maillage '" + LosketOverlayRig.SourceMesh(r).name + "', shader '" +
				(m != null && m.shader != null ? m.shader.name : "aucun") + "')");
		}

		/// <summary>Etendue d'une boite (trois demi-axes) le long d'une
		/// direction.</summary>
		private static float Reach(Vector3 dir, Vector3 x, Vector3 y, Vector3 z)
		{
			return Mathf.Abs(Vector3.Dot(dir, x)) + Mathf.Abs(Vector3.Dot(dir, y)) +
			       Mathf.Abs(Vector3.Dot(dir, z));
		}
	}
}
