using System.Collections.Generic;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Couleur du sol sous un vaisseau, lue dans le terrain lui-meme.
	///
	/// Sert aux astres qui n'ont pas de noeud LOSKET_BODY_DUST (planetes de
	/// mods sans patch pour Losket) : au lieu du gris-brun par defaut, la
	/// poussiere prend une teinte tiree de leur sol. Sert aussi a la pipette
	/// des outils de developpement, pour ecrire ces noeuds.
	///
	/// Lecture seule, et sans rien demander au generateur de terrain : KSP
	/// colore son terrain par sommet (PQSMod_VertexColorMap, PQSLandControl,
	/// PQSMod_HeightColorMap... ecrivent tous la couleur dans le maillage du
	/// morceau de terrain, PQ.mesh). On lit donc les couleurs de sommets du
	/// morceau survole, celui que touche un rayon tire vers le bas, et on en
	/// prend la moyenne. C'est la teinte de la carte de couleurs de l'astre a
	/// cet endroit, sans l'eclairage, les ombres ni l'atmosphere qu'aurait une
	/// capture d'ecran du sol.
	///
	/// Limites : un astre dont le terrain ne porte pas de couleurs de sommets
	/// (blanc partout, ou pas de canal) n'a pas de mesure, et garde le defaut.
	/// Un mod qui repeint le terrain par ses propres textures (Parallax) ne
	/// change pas ces couleurs : on lit celles de l'astre, pas celles du mod.
	/// </summary>
	public static class LosketGround
	{
		/// <summary>Couche des colliders du terrain et du bati (Local Scenery).</summary>
		public const int TerrainMask = 1 << 15;

		/// <summary>Derniere couleur de poussiere relevee par astre : sert quand
		/// aucun rayon ne touche le sol (tempete en altitude).</summary>
		private static readonly Dictionary<string, Color> lastDust = new Dictionary<string, Color>();

		private static readonly List<Color> scratch = new List<Color>(256);

		// Un morceau de terrain ne change pas de couleur : sa moyenne est gardee
		// deux secondes, le temps que plusieurs vaisseaux et la pipette la
		// lisent. Pas plus : KSP reemploie ses morceaux d'un endroit a l'autre.
		private static PQ cachedQuad;
		private static float cachedTime = -10f;
		private static bool cachedKnown;
		private static Color cachedRaw;

		/// <summary>Morceau de terrain a la verticale du vaisseau, a moins de
		/// range metres sous lui. Null si le rayon ne touche rien, ou touche du
		/// bati (pas de tir, piste, batiment d'un mod).</summary>
		public static PQ QuadUnder(Vessel vessel, float range)
		{
			if (vessel == null || vessel.mainBody == null) {
				return null;
			}
			var up = (vessel.transform.position - vessel.mainBody.position).normalized;
			RaycastHit hit;
			if (!Physics.Raycast(vessel.CoM + up * 2f, -up, out hit, range, TerrainMask,
				    QueryTriggerInteraction.Ignore)) {
				return null;
			}
			return hit.collider.GetComponentInParent<PQ>();
		}

		/// <summary>
		/// Couleur moyenne des sommets d'un morceau de terrain. Faux s'il n'en
		/// porte pas d'exploitable : pas de canal de couleur, tout blanc (la
		/// valeur par defaut du generateur, quand rien ne colore) ou tout noir.
		/// </summary>
		public static bool TryQuadColor(PQ quad, out Color raw)
		{
			raw = Color.black;
			if (quad == null) {
				return false;
			}
			var now = Time.realtimeSinceStartup;
			if (ReferenceEquals(quad, cachedQuad) && now - cachedTime < 2f) {
				raw = cachedRaw;
				return cachedKnown;
			}
			cachedQuad = quad;
			cachedTime = now;
			cachedKnown = false;

			var mesh = quad.mesh;
			if (mesh == null || !mesh.isReadable) {
				return false;
			}
			scratch.Clear();
			mesh.GetColors(scratch);
			if (scratch.Count == 0) {
				return false;
			}
			float r = 0f, g = 0f, b = 0f;
			for (var i = 0; i < scratch.Count; i++) {
				var c = scratch[i];
				r += c.r;
				g += c.g;
				b += c.b;
			}
			var n = scratch.Count;
			scratch.Clear();
			var mean = new Color(Mathf.Clamp01(r / n), Mathf.Clamp01(g / n), Mathf.Clamp01(b / n));
			var hi = Mathf.Max(mean.r, Mathf.Max(mean.g, mean.b));
			var lo = Mathf.Min(mean.r, Mathf.Min(mean.g, mean.b));
			if (hi < 0.02f || lo > 0.99f) {
				return false;
			}
			cachedRaw = mean;
			cachedKnown = true;
			raw = mean;
			return true;
		}

		/// <summary>
		/// De la couleur du sol a celle de sa poussiere. Une poussiere fine est
		/// plus terne et plus claire que la roche d'ou elle vient, et un depot
		/// tres sombre ou tres vif ne se lit pas comme de la poussiere sur une
		/// piece : la teinte est ramenee a 65 % de sa saturation, fondue a 20 %
		/// dans un gris clair, puis sa clarte bornee a la plage des couleurs de
		/// Configs/dust-colors.cfg (0,33 a 0,72 pour le canal le plus fort).
		/// Sur le sol de Duna (0,60 0,30 0,20) cela donne un tan proche de
		/// celui de la table.
		/// </summary>
		public static Color ToDust(Color raw)
		{
			var lum = 0.299f * raw.r + 0.587f * raw.g + 0.114f * raw.b;
			var c = Color.Lerp(raw, new Color(lum, lum, lum), 0.35f);
			c = Color.Lerp(c, new Color(0.62f, 0.60f, 0.57f), 0.2f);
			var hi = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
			if (hi > 1e-4f) {
				var k = Mathf.Clamp(hi, 0.33f, 0.72f) / hi;
				c = new Color(c.r * k, c.g * k, c.b * k);
			}
			c.a = 1f;
			return c;
		}

		/// <summary>
		/// Couleur de poussiere d'un astre sans entree dans la table : celle du
		/// morceau de terrain donne s'il en a une, sinon la derniere relevee sur
		/// cet astre, sinon fallback.
		/// </summary>
		public static Color DustFor(CelestialBody body, PQ quad, Color fallback)
		{
			Color raw;
			if (TryQuadColor(quad, out raw)) {
				var dust = ToDust(raw);
				if (!lastDust.ContainsKey(body.bodyName)) {
					LosketBootstrap.Log("pas de LOSKET_BODY_DUST pour " + body.bodyName +
						" : poussiere a la couleur du sol, #" + ColorUtility.ToHtmlStringRGB(dust) +
						" ici (sol #" + ColorUtility.ToHtmlStringRGB(raw) + ")");
				}
				lastDust[body.bodyName] = dust;
				return dust;
			}
			Color last;
			return lastDust.TryGetValue(body.bodyName, out last) ? last : fallback;
		}
	}
}
