using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Losket
{
	/// <summary>
	/// Rendu de la carte d'ombre du flux (voir LosketFlowShadow, qui la tient a
	/// jour). Ne depend que d'UnityEngine, pour pouvoir tourner tel quel dans
	/// le projet Unity des shaders, hors du jeu.
	/// </summary>
	public static class LosketFlowMap
	{
		/// <summary>Marge autour du vaisseau, en metres.</summary>
		private const float Margin = 0.1f;
		/// <summary>Valeur des texels vides : plus loin que tout.</summary>
		private const float Far = 10000f;

		private static readonly int FromWorldId = Shader.PropertyToID("_LosketFlowFromWorld");
		private static readonly List<Renderer> accepted = new List<Renderer>();

		/// <summary>Marge ajoutee a la distance de la piece la plus lointaine
		/// pour donner le rayon du vaisseau (reach) : la demi-longueur des plus
		/// grandes pieces connues, largement.</summary>
		public const float PartReach = 60f;

		/// <summary>
		/// Dessine la carte. origin, rotation : le repere motif (celui de la
		/// racine, sans echelle). worldDir : la direction d'ou vient le flux,
		/// celle que regardent les faces qui brulent. Rend la transformation
		/// espace motif -> carte (xy en 0..1, z = metres vers l'aval) et
		/// l'etendue de la carte (xy en metres, z = taille d'un texel, w =
		/// profondeur maximale en metres), a donner au shader d'overlay. Faux
		/// s'il n'y a rien a dessiner.
		///
		/// reach : rayon du vaisseau autour de origin, en metres (0 = sans
		/// limite). Un maillage dont la boite englobante en sort n'entre ni
		/// dans le cadrage ni dans la carte, et il est rendu dans rejected (qui
		/// peut etre null). Sans cette limite, UN maillage a la boite aberrante
		/// suffit a etaler la carte sur des kilometres : le vaisseau y tient
		/// alors dans moins d'un texel et la carte sort vide. Vu en vol le
		/// 2026-12-12 : carte de 14 km x 16 km pour un vaisseau de 12 m.
		/// </summary>
		public static bool Render(RenderTexture map, Material depthMaterial, CommandBuffer buffer,
			List<Renderer> casters, Vector3 origin, Quaternion rotation, Vector3 worldDir,
			float reach, List<Renderer> rejected,
			out Matrix4x4 fromPattern, out Vector4 extent, out int drawn)
		{
			fromPattern = Matrix4x4.identity;
			extent = Vector4.zero;
			accepted.Clear();
			if (rejected != null) {
				rejected.Clear();
			}
			// Repere de la carte, en axes monde : d vers l'amont, u et v en
			// travers.
			var d = worldDir.normalized;
			var u = Vector3.Cross(d, Mathf.Abs(Vector3.Dot(d, rotation * Vector3.up)) < 0.9f
				? rotation * Vector3.up : rotation * Vector3.right).normalized;
			var v = Vector3.Cross(d, u);

			// Etendue du vaisseau dans ce repere : boites englobantes en axes
			// monde, projetees.
			float uMin = float.MaxValue, uMax = float.MinValue;
			float vMin = float.MaxValue, vMax = float.MinValue;
			var tMin = float.MaxValue;
			var tMax = float.MinValue;
			drawn = 0;
			for (var i = 0; i < casters.Count; i++) {
				var r = casters[i];
				if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) {
					continue;
				}
				var b = r.bounds;
				var c = b.center - origin;
				var e = b.extents;
				// Ecrit pour qu'une boite a valeurs non finies soit ecartee aussi.
				if (reach > 0f && !(c.magnitude + e.magnitude <= reach)) {
					if (rejected != null) {
						rejected.Add(r);
					}
					continue;
				}
				accepted.Add(r);
				var cu = Vector3.Dot(c, u);
				var eu = Mathf.Abs(u.x) * e.x + Mathf.Abs(u.y) * e.y + Mathf.Abs(u.z) * e.z;
				var cv = Vector3.Dot(c, v);
				var ev = Mathf.Abs(v.x) * e.x + Mathf.Abs(v.y) * e.y + Mathf.Abs(v.z) * e.z;
				var cd = Vector3.Dot(c, d);
				var ed = Mathf.Abs(d.x) * e.x + Mathf.Abs(d.y) * e.y + Mathf.Abs(d.z) * e.z;
				uMin = Mathf.Min(uMin, cu - eu);
				uMax = Mathf.Max(uMax, cu + eu);
				vMin = Mathf.Min(vMin, cv - ev);
				vMax = Mathf.Max(vMax, cv + ev);
				// La profondeur croit vers l'aval : le point le plus en amont
				// est a zero.
				tMin = Mathf.Min(tMin, -(cd + ed));
				tMax = Mathf.Max(tMax, -(cd - ed));
				drawn++;
			}
			if (drawn == 0) {
				return false;
			}
			uMin -= Margin;
			vMin -= Margin;
			var du = uMax + Margin - uMin;
			var dv = vMax + Margin - vMin;

			// Espace motif -> carte. Le motif est le monde vu de la racine :
			// une rotation et une translation, donc les memes produits
			// scalaires avec les axes ramenes dans son repere.
			var toPattern = Quaternion.Inverse(rotation);
			var up = toPattern * u;
			var vp = toPattern * v;
			var dp = toPattern * d;
			fromPattern.SetRow(0, new Vector4(up.x / du, up.y / du, up.z / du, -uMin / du));
			fromPattern.SetRow(1, new Vector4(vp.x / dv, vp.y / dv, vp.z / dv, -vMin / dv));
			fromPattern.SetRow(2, new Vector4(-dp.x, -dp.y, -dp.z, -tMin));
			fromPattern.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
			var fromWorld = fromPattern * Matrix4x4.TRS(origin, rotation, Vector3.one).inverse;

			// La transformation voyage DANS la liste de commandes, pas sur le
			// materiau : celui-ci est commun a toutes les cartes, et plusieurs
			// peuvent etre dessinees a la suite (un vaisseau et son etage
			// largue). Precaution, pas un defaut constate. Ne jamais poser cette
			// matrice sur le materiau : elle y masquerait la globale.
			buffer.Clear();
			buffer.SetGlobalMatrix(FromWorldId, fromWorld);
			buffer.SetRenderTarget(map);
			buffer.ClearRenderTarget(false, true, new Color(Far, Far, Far, Far));
			for (var i = 0; i < accepted.Count; i++) {
				var r = accepted[i];
				var count = SubMeshCount(r);
				for (var s = 0; s < count; s++) {
					buffer.DrawRenderer(r, depthMaterial, s, 0);
				}
			}
			accepted.Clear();
			var active = RenderTexture.active;
			Graphics.ExecuteCommandBuffer(buffer);
			RenderTexture.active = active;

			extent = new Vector4(du, dv, Mathf.Max(du / map.width, dv / map.height),
				tMax - tMin + Margin);
			return true;
		}

		private static int SubMeshCount(Renderer r)
		{
			var skinned = r as SkinnedMeshRenderer;
			Mesh mesh;
			if (skinned != null) {
				mesh = skinned.sharedMesh;
			} else {
				var filter = r.GetComponent<MeshFilter>();
				mesh = filter != null ? filter.sharedMesh : null;
			}
			return mesh != null ? mesh.subMeshCount : 0;
		}

		// --- Cartes de vol : figees, gardees en memoire et sur disque ---
		// La carte de l'apercu est une texture de rendu en flottants, refaite
		// en continu. Celle du vol est capturee une fois et doit durer : elle
		// est relue du GPU et empaquetee sur 16 bits, deux octets par texel
		// (octet fort dans le rouge, octet faible dans le vert), ce qui se
		// range tel quel dans un PNG. 65535 = texel vide.

		/// <summary>Detruit un objet Unity, y compris hors du jeu (projet Unity
		/// des shaders, ou Destroy n'est pas permis).</summary>
		private static void Discard(Object o)
		{
			if (Application.isPlaying) {
				Object.Destroy(o);
			} else {
				Object.DestroyImmediate(o);
			}
		}

		/// <summary>Valeur empaquetee d'un texel vide.</summary>
		private const int Empty = 65535;

		/// <summary>
		/// Relit la carte rendue et l'empaquette. range : profondeur maximale
		/// en metres (w de l'etendue rendue par Render), a redonner au shader.
		/// </summary>
		public static byte[] ReadPacked(RenderTexture map, float range)
		{
			int filled;
			return ReadPacked(map, range, out filled);
		}

		/// <summary>Idem ; filled : nombre de texels ou le vaisseau est dessine.
		/// Zero = carte vide, donc ratee : a ne pas garder.</summary>
		public static byte[] ReadPacked(RenderTexture map, float range, out int filled)
		{
			filled = 0;
			var w = map.width;
			var h = map.height;
			var read = new Texture2D(w, h, TextureFormat.RFloat, false, true);
			var active = RenderTexture.active;
			RenderTexture.active = map;
			read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
			RenderTexture.active = active;
			var depth = read.GetRawTextureData<float>();
			var packed = new byte[w * h * 2];
			var scale = (Empty - 1) / Mathf.Max(range, 1e-3f);
			for (var i = 0; i < w * h; i++) {
				var d = depth[i];
				var v = d >= Far * 0.5f ? Empty : Mathf.Clamp((int)(d * scale + 0.5f), 0, Empty - 1);
				if (v != Empty) {
					filled++;
				}
				packed[2 * i] = (byte)(v >> 8);
				packed[2 * i + 1] = (byte)(v & 0xFF);
			}
			Discard(read);
			return packed;
		}

		/// <summary>Texture d'une carte empaquetee (carree), prete pour le
		/// shader : _ShadowPacked = 1.</summary>
		public static Texture2D TextureFromPacked(byte[] packed)
		{
			var size = Mathf.RoundToInt(Mathf.Sqrt(packed.Length / 2));
			Texture2D tex;
			if (SystemInfo.SupportsTextureFormat(TextureFormat.RG16)) {
				tex = new Texture2D(size, size, TextureFormat.RG16, false, true);
				tex.LoadRawTextureData(packed);
			} else {
				tex = new Texture2D(size, size, TextureFormat.RGB24, false, true);
				tex.LoadRawTextureData(Rgb(packed));
			}
			tex.name = "LosketFlowDepth";
			tex.filterMode = FilterMode.Point;
			tex.wrapMode = TextureWrapMode.Clamp;
			tex.Apply(false, true);
			return tex;
		}

		private static byte[] Rgb(byte[] packed)
		{
			var n = packed.Length / 2;
			var rgb = new byte[n * 3];
			for (var i = 0; i < n; i++) {
				rgb[3 * i] = packed[2 * i];
				rgb[3 * i + 1] = packed[2 * i + 1];
			}
			return rgb;
		}

		/// <summary>Carte empaquetee -> fichier PNG (rouge et vert).</summary>
		public static byte[] EncodePng(byte[] packed)
		{
			var size = Mathf.RoundToInt(Mathf.Sqrt(packed.Length / 2));
			var tex = new Texture2D(size, size, TextureFormat.RGB24, false, true);
			tex.LoadRawTextureData(Rgb(packed));
			tex.Apply(false, false);
			var png = tex.EncodeToPNG();
			Discard(tex);
			return png;
		}

		/// <summary>Fichier PNG -> carte empaquetee. Null si le fichier n'est
		/// pas une image carree lisible.</summary>
		public static byte[] DecodePng(byte[] png)
		{
			var tex = new Texture2D(2, 2, TextureFormat.RGB24, false, true);
			byte[] packed = null;
			if (tex.LoadImage(png, false) && tex.width == tex.height && tex.width > 2) {
				var px = tex.GetPixels32();
				packed = new byte[px.Length * 2];
				for (var i = 0; i < px.Length; i++) {
					packed[2 * i] = px[i].r;
					packed[2 * i + 1] = px[i].g;
				}
			}
			Discard(tex);
			return packed;
		}
	}
}
