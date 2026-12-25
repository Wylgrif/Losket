using System;
using System.Collections.Generic;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Carte continue d'un bouclier de tuiles en vraie geometrie, pour que le
	/// motif Tuiles y marche comme sur une texture peinte.
	///
	/// Le motif Tuiles lit les joints dans la texture de base de la piece et
	/// remonte le courant en espace UV (LosketBurnOverlay.cginc) : il lui faut
	/// des UV CONTINUS d'une tuile a la suivante, et une carte ou les joints
	/// sont traces. Les tuiles de Procedural Tiled Heatshield n'ont ni l'un ni
	/// l'autre : chaque tuile est un petit maillage a part, plaque sur une case
	/// au hasard d'un atlas 4x4, et le joint est un vide entre deux maillages.
	///
	/// On fabrique donc les deux a partir de la geometrie :
	///  1. les tuiles sont les composantes du maillage (sommets partages) dont
	///     les UV couvrent une surface, hors des sous-maillages du mod qui
	///     n'en sont pas (ses joints, son dos, sa nappe de lueur : voir
	///     LosketTiledShield.TileLayout). Leurs flancs, les tuiles partielles
	///     pleines et la peau de remplissage ont des UV degeneres : mesure sur
	///     les capots livres par le mod, 310 composantes sur 1480 pour les 311
	///     tuiles annoncees du cockpit Mk1. Depuis la version 2.0.0 une tuile
	///     coupee par un bord est une soupe de triangles sans sommets communs :
	///     on les recoud par leurs sommets confondus (meme place, memes UV,
	///     Weld), et ce qui reste en miettes n'est pas compte pour une tuile
	///     (MinTile). Sans cela, 8310 "tuiles" pour les 2512 du cockpit Mk3 ;
	///  2. on deplie le graphe des tuiles voisines (centres a moins d'un pas
	///     et demi) depuis la tuile la plus exposee, de proche en proche et par
	///     plus court chemin : chaque tuile est posee dans le plan a partir de
	///     sa voisine deja posee, le repere tangent transporte de l'une a
	///     l'autre par la plus petite rotation. Exact sur une surface
	///     developpable (plan, cylindre, cone), ce qui couvre presque toutes les
	///     coques ; sur un nez bombe la carte se dechire. Une tuile qui
	///     retomberait sur une tuile posee ailleurs sur la coque n'est pas posee
	///     par ce chemin-la : faute d'un autre, elle ouvre un nouveau feuillet,
	///     range a cote. La carte se coupe donc plutot que de se recouvrir ;
	///  2 bis. chaque tuile n'a ete posee que d'apres UNE voisine, celle de son
	///     chemin. Les petites erreurs de chaque pas s'additionnent le long des
	///     chemins : deux voisines atteintes par deux chemins differents se
	///     retrouvaient decalees de 10 a 20 % d'un pas, et le contour de l'une
	///     debordait dans l'autre - des traits fantomes en escalier le long de
	///     ces lignes de partage (premier essai en jeu). On repartit donc
	///     l'erreur : quelques dizaines de passes ou chaque tuile est remise a
	///     la moyenne des places que lui donnent TOUTES ses voisines. Le
	///     decalage, concentre sur une ligne, s'etale sur une dizaine de
	///     tuiles et tombe sous le texel. (Un reseau fixe de cases entieres a
	///     ete essaye a la place : sur un cone le reseau des tuiles tourne
	///     avec la surface, et les tuiles pivotaient dans leurs cases.)
	///  2 ter. il reste des tuiles qui se marchent dessus, la ou la surface
	///     n'est pas developpable ou la ou deux branches se rejoignent : le
	///     contour de l'une se tracait alors dans l'autre. Ces tuiles-la sont
	///     retrecies dans la carte autour de leur centre, juste assez pour ne
	///     plus se recouvrir. Mesure sur six capots du mod en comptant les
	///     texels que deux tuiles se disputent : 11 a 24 fois moins sur cinq
	///     d'entre eux (2,6 % -> 0,11 % sur le cockpit Mk1), 3 fois moins sur
	///     le nez bombe a tuiles carrees du Mk3, ou des rangees de raccord en
	///     demi-tuiles restent posees sur leurs voisines. (Essaye sans effet
	///     mesurable : poser chaque tuile a la moyenne des places que lui
	///     donnent toutes ses voisines deja posees, refuser une place trop
	///     proche d'une voisine, elargir la garde entre branches, tenir
	///     compte de la rotation d'une tuile par rapport a sa voisine.)
	///  3. chaque sommet recoit pour UV la position de sa tuile plus son ecart
	///     dans le repere de cette tuile ; ce qui n'est pas une tuile suit la
	///     tuile la plus proche ;
	///  4. le contour de chaque tuile (ses aretes de bord) est trace dans deux
	///     textures : la "texture de base" a joints clairs que lit le lisere de
	///     pres, et la carte de joints a demi-resolution, au format que cuit
	///     LosketOverlayRig.SeamMapFor. Les traits tombent sur les bords des
	///     tuiles par construction : ils sont traces avec les UV du maillage.
	///
	/// Tout se fait sur le processeur, sans passe de rendu : le resultat ne
	/// depend ni du sens des cibles de rendu ni d'un shader de trace.
	/// Prototype et mesures : memoire du projet, "tuiles en vraie geometrie".
	/// </summary>
	internal sealed class LosketTileChart
	{
		/// <summary>Copie du maillage d'origine, UV = carte (0..1).</summary>
		public Mesh Mesh { get; private set; }
		/// <summary>Joints clairs sur fond sombre, a la densite d'une texture de
		/// tuiles peinte : lue par le lisere de pres (_TileBase).</summary>
		public Texture2D Base { get; private set; }
		/// <summary>Carte de joints (_SeamMap), moitie de Base.</summary>
		public Texture2D Seam { get; private set; }
		public int Tiles { get; private set; }
		public int Sheets { get; private set; }
		public float Pitch { get; private set; }
		/// <summary>Texels de la carte de joints par unite du maillage.</summary>
		private float seamTexelsPerUnit;

		// --- Taille des coulures sur des tuiles en relief ----------------------
		//
		// Les cellules de tirage du motif (quels joints fuient) se comptent en
		// texels de la carte. Sur une texture peinte cela revient a les compter
		// en tuiles : 1,25 tuile au reglage par defaut. Les tuiles du mod font
		// 10 cm, parfois 3, la ou celles du Starship SEP en font 30 : comptees
		// en tuiles, les fuites y etaient trois a dix fois plus etroites, pour
		// des coulures toujours longues de 50 cm. Deux defauts en sortaient.
		// Des coulures en cheveux, que le joueur a trouvees trop maigres
		// (2026-11-28 : "multiplier la quantite/taille des traces blanches de
		// 1,5 environ"). Et un depot en plumes de fougere : une fuite large de
		// 4 cm, lue tous les 3 cm par la marche du shader (16 pas sur la
		// longueur de la coulure), s'allume et s'eteint au gre du decalage de
		// depart.
		//
		// Sur des tuiles en relief les cellules se donnent donc en metres, les
		// memes quelle que soit la tuile : un vaisseau qui mele des tuiles de 3
		// et de 10 cm porte partout les memes coulures. Regle hors jeu, avec le
		// vrai shader, sur un capot Mk2 a tuiles carrees de 10 cm, en moyenne
		// sur huit tirages : coulures 1,5 fois plus longues et 2,25 fois plus
		// larges qu'avant, moins nombreuses, 1,4 fois plus de blanc au total
		// (1,9 fois vu de pres), plumes estompees (la fuite fait desormais
		// 1,8 pas de marche). Allonger et elargir du meme facteur 1,5 donnait
		// 1,6 fois plus de blanc mais gardait les plumes ; toucher en plus a
		// la part de joints qui fuient est trop brutal (1,25 fois plus de
		// fuites : encore 1,7 fois plus de blanc).

		/// <summary>Cote d'une cellule de tirage, en metres, au reglage par
		/// defaut du curseur "taille des tuiles" (0,25).</summary>
		private const float ReliefCell = 0.28f;
		/// <summary>Allongement des coulures sur des tuiles en relief.</summary>
		public const float StreakScale = 1.5f;

		/// <summary>
		/// Valeur de _TileSize a donner au shader pour ces tuiles : le curseur
		/// du joueur, converti de metres en texels de la carte (le shader compte
		/// 128 texels par unite de _TileSize, soit 32 a 0,25). Une carte moins
		/// fine que la reference (tres grand bouclier) est prise en compte au
		/// passage. metresPerUnit : echelle du maillage dans le monde.
		/// </summary>
		public float TileSizeFor(float tileSize, float metresPerUnit)
		{
			return ReliefCell * (tileSize / 0.25f) * seamTexelsPerUnit /
				(128f * Mathf.Max(metresPerUnit, 1e-4f));
		}

		// --- Calage sur la reference validee en jeu (Starship SEP) -------------

		/// <summary>Texels de la texture de base par tuile : les hexagones du
		/// Starship SEP en font 51, c'est sur eux que le motif a ete regle
		/// (cellules de tirage, largeur du lisere).</summary>
		private const float TexelsPerTile = 51f;
		/// <summary>En dessous, les tuiles ne se distinguent plus dans la carte :
		/// on previent dans le journal.</summary>
		private const float MinTexelsPerTile = 24f;
		private const int MaxSize = 4096;
		private const int Margin = 8;
		/// <summary>Densite moyenne de la carte de joints sur les tuiles du
		/// Starship SEP (LosketSeamMap.shader). L'intensite des traits est
		/// reglee pour y retomber : meme quantite de depot au meme reglage.</summary>
		private const float SeamDensity = 0.045f;
		/// <summary>Valeurs du canal rouge de la texture de base (R8, lue en
		/// luminance 0,299 R) : fond 0,08 et joint 0,30, le rapport des tuiles
		/// du Starship SEP Block 3.</summary>
		private const byte BaseDark = 69;
		private const byte BaseLight = 255;
		/// <summary>Passes de repartition de l'erreur de depliage : a chacune,
		/// un decalage s'etale d'une tuile de plus de part et d'autre.</summary>
		private const int RelaxPasses = 60;
		/// <summary>Une tuile n'est jamais retrecie en dessous de cette part de
		/// sa taille : au-dela, la carte est fausse et un contour fantome vaut
		/// mieux qu'une tuile reduite a un point.</summary>
		private const float MinScale = 0.5f;
		/// <summary>Place qu'il faut a deux tuiles dans la carte, en part de la
		/// somme de leurs rayons (disque de meme aire) : en dessous, elles sont
		/// retrecies. Entre deux tuiles sans lien, 0,9 - un peu moins que deux
		/// hexagones cote a cote. Entre voisines liees c'est l'ecart attendu
		/// qui fait foi, et cette regle-ci ne rattrape que le recouvrement
		/// franc (demi-tuiles d'une rangee de raccord) : a 0,9 elle retrecissait
		/// les deux tiers des tuiles rectangulaires d'un cone, pour rien.</summary>
		private const float LooseRoom = 0.9f;
		private const float LinkedRoom = 0.7f;
		/// <summary>Aire d'une tuile en dessous de laquelle c'est une miette de
		/// decoupe, en part de la tuile typique : elle suit la tuile voisine au
		/// lieu d'avoir sa place et son contour.</summary>
		private const float MinTile = 0.05f;

		// --- Cache par maillage d'origine -----------------------------------

		private struct Signature : IEquatable<Signature>
		{
			public int Vertices, SubMeshes;
			public uint Indices;
			public Vector3 Center, Size;

			public static Signature Of(Mesh m)
			{
				var s = new Signature { Vertices = m.vertexCount, SubMeshes = m.subMeshCount };
				for (var i = 0; i < s.SubMeshes; i++) {
					s.Indices = s.Indices * 31u + m.GetIndexCount(i);
				}
				var b = m.bounds;
				s.Center = b.center;
				s.Size = b.size;
				return s;
			}

			public bool Equals(Signature o)
			{
				return Vertices == o.Vertices && SubMeshes == o.SubMeshes && Indices == o.Indices &&
				       Center == o.Center && Size == o.Size;
			}
		}

		private sealed class Entry
		{
			public LosketTileChart Chart;
			public Signature Sig;
			public float ChangedAt;
			public bool Failed;
		}

		private static readonly Dictionary<Mesh, Entry> cache = new Dictionary<Mesh, Entry>();
		private static readonly List<Mesh> deadScratch = new List<Mesh>();
		private static int lastBuildFrame = -1;
		private static int requests;
		private static SceneHook hook;

		/// <summary>Porte l'abonnement au changement de scene. Les evenements
		/// de KSP notent l'objet qui s'abonne (EvtDelegate lit evt.Target) :
		/// une methode statique n'en a pas et l'abonnement leve une exception
		/// (vu au premier essai en jeu).</summary>
		private sealed class SceneHook
		{
			public void OnSceneChange(GameScenes scene)
			{
				ReleaseAll();
			}
		}

		/// <summary>Delai apres le dernier changement du maillage avant de
		/// refaire la carte : dans l'editeur le mod reconstruit ses tuiles a
		/// chaque cran de curseur.</summary>
		private const float Debounce = 0.35f;

		/// <summary>
		/// Carte du maillage, ou null tant qu'elle n'est pas prete (une seule
		/// construction par image, delai apres un changement) ou si le maillage
		/// n'a pas de tuiles reconnaissables. A appeler a chaque image : c'est
		/// l'appel qui detecte que le mod a reconstruit ses tuiles.
		/// layout : decoupage du maillage (LosketTiledShield.LayoutOf).
		/// windward : normale des faces les plus exposees, repere du maillage ;
		/// la carte part de la, ses coupures tombent a l'oppose.
		/// </summary>
		public static LosketTileChart For(Mesh source, LosketTiledShield.TileLayout layout, Vector3 windward)
		{
			if (source == null) {
				return null;
			}
			if (hook == null) {
				hook = new SceneHook();
				GameEvents.onGameSceneLoadRequested.Add(hook.OnSceneChange);
			}
			if ((++requests & 1023) == 0) {
				Sweep();
			}

			var sig = Signature.Of(source);
			Entry e;
			if (!cache.TryGetValue(source, out e)) {
				e = new Entry { Sig = sig, ChangedAt = Time.realtimeSinceStartup };
				cache[source] = e;
			} else if (!sig.Equals(e.Sig)) {
				// Tuiles reconstruites sur place : l'ancienne carte ne vaut plus
				// rien, ses UV ne sont meme plus en nombre.
				e.Sig = sig;
				e.ChangedAt = Time.realtimeSinceStartup;
				e.Failed = false;
				if (e.Chart != null) {
					e.Chart.Release();
					e.Chart = null;
				}
			}
			if (e.Chart != null || e.Failed) {
				return e.Chart;
			}
			if (Time.realtimeSinceStartup - e.ChangedAt < Debounce || Time.frameCount == lastBuildFrame) {
				return null;
			}
			lastBuildFrame = Time.frameCount;
			try {
				e.Chart = Build(source, layout, windward);
			} catch (Exception ex) {
				LosketBootstrap.LogError("carte de tuiles de '" + source.name + "' : " + ex);
				e.Chart = null;
			}
			e.Failed = e.Chart == null;
			return e.Chart;
		}

		/// <summary>Libere les cartes dont le maillage d'origine a ete detruit.</summary>
		private static void Sweep()
		{
			deadScratch.Clear();
			foreach (var pair in cache) {
				if (pair.Key == null) {
					deadScratch.Add(pair.Key);
				}
			}
			for (var i = 0; i < deadScratch.Count; i++) {
				var e = cache[deadScratch[i]];
				if (e.Chart != null) {
					e.Chart.Release();
				}
				cache.Remove(deadScratch[i]);
			}
			deadScratch.Clear();
		}

		private static void ReleaseAll()
		{
			foreach (var e in cache.Values) {
				if (e.Chart != null) {
					e.Chart.Release();
				}
			}
			cache.Clear();
		}

		private void Release()
		{
			if (Mesh != null) {
				UnityEngine.Object.Destroy(Mesh);
			}
			if (Base != null) {
				UnityEngine.Object.Destroy(Base);
			}
			if (Seam != null) {
				UnityEngine.Object.Destroy(Seam);
			}
			Mesh = null;
			Base = null;
			Seam = null;
		}

		// --- Construction ----------------------------------------------------

		private static LosketTileChart Build(Mesh source, LosketTiledShield.TileLayout layout, Vector3 windward)
		{
			if (!source.isReadable) {
				LosketBootstrap.Log("carte de tuiles : maillage '" + source.name + "' illisible, pas de motif Tuiles dessus");
				return null;
			}
			var started = Time.realtimeSinceStartup;
			var verts = source.vertices;
			var uvs = source.uv;
			int tileTris;
			var tris = Triangles(source, layout, out tileTris);
			var nv = verts.Length;
			var nt = tris.Length / 3;
			if (nv == 0 || nt == 0 || uvs.Length != nv) {
				return null;
			}

			// 1. Composantes par sommets partages.
			var parent = new int[nv];
			for (var i = 0; i < nv; i++) {
				parent[i] = i;
			}
			var weld = Weld(verts, uvs, tris, tileTris);
			for (var i = 0; i < nv; i++) {
				if (weld[i] != i) {
					parent[Find(parent, i)] = Find(parent, weld[i]);
				}
			}
			for (var t = 0; t < nt; t++) {
				var a = Find(parent, tris[3 * t]);
				var b = Find(parent, tris[3 * t + 1]);
				if (b != a) {
					parent[b] = a;
				}
				var c = Find(parent, tris[3 * t + 2]);
				if (c != a) {
					parent[c] = a;
				}
			}
			var compOf = new int[nv];
			var nc = 0;
			for (var i = 0; i < nv; i++) {
				compOf[i] = -1;
			}
			for (var t = 0; t < nt; t++) {
				var root = Find(parent, tris[3 * t]);
				if (compOf[root] < 0) {
					compOf[root] = nc++;
				}
			}
			for (var i = 0; i < nv; i++) {
				var root = Find(parent, i);
				compOf[i] = compOf[root];   // -1 : sommet sans triangle
			}

			// 2. Par composante : aire vectorielle, centre, aire des UV, plus
			// longue arete.
			var cArea = new Vector3[nc];
			var cCenter = new Vector3[nc];
			var cWeight = new float[nc];
			var cUv = new float[nc];
			var cEdge = new float[nc];
			var cTris = new int[nc];
			for (var t = 0; t < nt; t++) {
				int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
				var c = compOf[i0];
				Vector3 p0 = verts[i0], p1 = verts[i1], p2 = verts[i2];
				var av = 0.5f * Vector3.Cross(p1 - p0, p2 - p0);
				var area = av.magnitude;
				cTris[c]++;
				cArea[c] += av;
				cCenter[c] += (p0 + p1 + p2) * (area / 3f);
				cWeight[c] += area;
				if (t < tileTris) {
					Vector2 u0 = uvs[i0], u1 = uvs[i1], u2 = uvs[i2];
					cUv[c] += Mathf.Abs((u1.x - u0.x) * (u2.y - u0.y) - (u1.y - u0.y) * (u2.x - u0.x));
				}
				var edge = Mathf.Max((p1 - p0).sqrMagnitude,
					Mathf.Max((p2 - p1).sqrMagnitude, (p0 - p2).sqrMagnitude));
				if (edge > cEdge[c]) {
					cEdge[c] = edge;
				}
			}

			// 3. Les tuiles : composantes aux UV non degeneres, miettes a part.
			// Tuile typique : celle qui partage l'aire carrelee en deux. Une
			// mediane en nombre tomberait dans les miettes, bien plus nombreuses.
			var tileOf = new int[nc];
			var tiles = 0;
			var candidates = new List<float>();
			var candidateArea = 0f;
			for (var c = 0; c < nc; c++) {
				if (cUv[c] > 1e-7f) {
					candidates.Add(cArea[c].magnitude);
					candidateArea += cArea[c].magnitude;
				}
			}
			candidates.Sort();
			var typical = 0f;
			for (int i = 0, n = candidates.Count; i < n && candidateArea > 0f; i++) {
				typical += candidates[i];
				if (typical >= 0.5f * candidateArea) {
					typical = candidates[i];
					break;
				}
			}
			var smallestTile = Mathf.Max(1e-6f, MinTile * typical);
			for (var c = 0; c < nc; c++) {
				cEdge[c] = Mathf.Sqrt(cEdge[c]);
				if (cWeight[c] > 0f) {
					cCenter[c] /= cWeight[c];
				}
				tileOf[c] = cUv[c] > 1e-7f && cArea[c].magnitude > smallestTile ? tiles++ : -1;
			}
			if (tiles < 3) {
				LosketBootstrap.Log("carte de tuiles : '" + source.name + "' n'a pas de tuiles reconnaissables (" +
					nc + " composantes)");
				return null;
			}
			var tCenter = new Vector3[tiles];
			var tNormal = new Vector3[tiles];
			var faces = new float[tiles];
			var radius = new float[tiles];   // rayon du disque de meme aire
			for (var c = 0; c < nc; c++) {
				var k = tileOf[c];
				if (k >= 0) {
					tCenter[k] = cCenter[c];
					faces[k] = cArea[c].magnitude;
					tNormal[k] = cArea[c] / faces[k];
					radius[k] = Mathf.Sqrt(faces[k] / Mathf.PI);
				}
			}

			var tiledArea = 0f;
			for (var k = 0; k < tiles; k++) {
				tiledArea += faces[k];
			}

			// 4. Pas du reseau : mediane de la distance au plus proche voisin.
			Array.Sort(faces);
			var side = Mathf.Sqrt(faces[tiles / 2]);
			var grid = new Grid(tCenter, 2f * side);
			var nearest = new float[tiles];
			var found = 0;
			for (var k = 0; k < tiles; k++) {
				var d = grid.NearestOther(tCenter, k);
				if (d < float.MaxValue) {
					nearest[found++] = d;
				}
			}
			if (found == 0) {
				return null;
			}
			Array.Sort(nearest, 0, found);
			var pitch = nearest[found / 2];
			var reach = 1.45f * pitch;
			if (reach > grid.Cell) {
				grid = new Grid(tCenter, reach);
			}

			// 5. Developpement, feuillet par feuillet.
			var pos = new Vector2[tiles];
			var e1 = new Vector3[tiles];
			var e2 = new Vector3[tiles];
			var sheet = new int[tiles];
			var order = new int[tiles];
			var keys = new float[tiles];
			var hint = windward.sqrMagnitude > 1e-6f ? windward.normalized : Vector3.zero;
			if (hint == Vector3.zero) {
				var sum = Vector3.zero;
				for (var c = 0; c < nc; c++) {
					if (tileOf[c] >= 0) {
						sum += cArea[c];
					}
				}
				hint = sum.sqrMagnitude > 1e-9f ? sum.normalized : Vector3.up;
			}
			for (var k = 0; k < tiles; k++) {
				sheet[k] = -1;
				order[k] = k;
				keys[k] = -Vector3.Dot(tNormal[k], hint);
			}
			Array.Sort(keys, order);

			var heap = new Heap();
			var occupied = new Dictionary<long, int>();
			var cell = 0.5f * pitch;
			var clear = 0.8f * pitch;
			var near = new List<int>();
			var sheets = 0;
			for (var s = 0; s < tiles; s++) {
				var seed = order[s];
				if (sheet[seed] >= 0) {
					continue;
				}
				var id = sheets++;
				occupied.Clear();
				heap.Clear();
				Frame(tNormal[seed], out e1[seed], out e2[seed]);
				pos[seed] = Vector2.zero;
				heap.Push(0f, seed, -1);
				while (heap.Count > 0) {
					float dist;
					int k, from;
					heap.Pop(out dist, out k, out from);
					if (sheet[k] >= 0) {
						continue;
					}
					var p = Vector2.zero;
					Vector3 f1 = e1[k], f2 = e2[k];
					if (from >= 0) {
						p = pos[from] + Offset(from, k, tCenter, tNormal, e1[from], e2[from], out f1, out f2);
						// Place deja prise par une tuile d'ailleurs : la surface
						// n'est pas developpable ici. La tuile attendra un autre
						// chemin, ou un autre feuillet.
						if (Occupied(occupied, pos, tCenter, k, p, cell, clear, reach)) {
							continue;
						}
					}
					sheet[k] = id;
					pos[k] = p;
					e1[k] = f1;
					e2[k] = f2;
					occupied[Cell2(p, cell)] = k;
					grid.Near(tCenter, k, reach, near);
					for (var n = 0; n < near.Count; n++) {
						var j = near[n];
						if (sheet[j] < 0 && Vector3.Dot(tNormal[j], tNormal[k]) > 0f) {
							heap.Push(dist + (tCenter[j] - tCenter[k]).magnitude, j, k);
						}
					}
				}
			}

			// 5 bis. Liens entre voisines d'un meme feuillet, avec l'ecart que
			// chacune mesure vers l'autre dans son propre repere ; puis
			// repartition de l'erreur.
			var linkStart = new int[tiles + 1];
			var linkTo = new List<int>(tiles * 6);
			var linkOffset = new List<Vector2>(tiles * 6);
			for (var k = 0; k < tiles; k++) {
				linkStart[k] = linkTo.Count;
				grid.Near(tCenter, k, reach, near);
				for (var n = 0; n < near.Count; n++) {
					var j = near[n];
					if (sheet[j] != sheet[k] || Vector3.Dot(tNormal[j], tNormal[k]) <= 0f) {
						continue;
					}
					Vector3 g1, g2;
					var o = Offset(k, j, tCenter, tNormal, e1[k], e2[k], out g1, out g2);
					// Deux tuiles proches sur la coque mais loin dans la carte
					// sont de part et d'autre d'une coupure : pas de lien.
					if ((pos[j] - pos[k] - o).sqrMagnitude > 0.25f * pitch * pitch) {
						continue;
					}
					linkTo.Add(j);
					linkOffset.Add(o);
				}
			}
			linkStart[tiles] = linkTo.Count;
			float before, after;
			var shiftedBefore = Misfit(pos, linkStart, linkTo, linkOffset, pitch, out before);
			Relax(pos, linkStart, linkTo, linkOffset, RelaxPasses);
			var shiftedAfter = Misfit(pos, linkStart, linkTo, linkOffset, pitch, out after);

			var sheetMin = new List<Vector2>(sheets);
			var sheetMax = new List<Vector2>(sheets);
			for (var g = 0; g < sheets; g++) {
				sheetMin.Add(new Vector2(float.MaxValue, float.MaxValue));
				sheetMax.Add(new Vector2(float.MinValue, float.MinValue));
			}
			for (var k = 0; k < tiles; k++) {
				sheetMin[sheet[k]] = Vector2.Min(sheetMin[sheet[k]], pos[k]);
				sheetMax[sheet[k]] = Vector2.Max(sheetMax[sheet[k]], pos[k]);
			}

			// 6. Rangement des feuillets, par etageres : le plus haut d'abord.
			var pad = 1.5f * pitch;
			var offset = new Vector2[sheets];
			var byHeight = new int[sheets];
			var heights = new float[sheets];
			var total = 0f;
			var widest = 0f;
			for (var g = 0; g < sheets; g++) {
				var size = sheetMax[g] - sheetMin[g] + new Vector2(2f * pad, 2f * pad);
				byHeight[g] = g;
				heights[g] = -size.y;
				total += size.x * size.y;
				widest = Mathf.Max(widest, size.x);
			}
			Array.Sort(heights, byHeight);
			var rowWidth = Mathf.Max(widest, 1.3f * Mathf.Sqrt(total));
			float x = 0f, y = 0f, rowHeight = 0f, width = 0f;
			for (var r = 0; r < sheets; r++) {
				var g = byHeight[r];
				var size = sheetMax[g] - sheetMin[g] + new Vector2(2f * pad, 2f * pad);
				if (x > 0f && x + size.x > rowWidth) {
					x = 0f;
					y += rowHeight;
					rowHeight = 0f;
				}
				offset[g] = new Vector2(x + pad, y + pad) - sheetMin[g];
				x += size.x;
				rowHeight = Mathf.Max(rowHeight, size.y);
				width = Mathf.Max(width, x);
			}
			var height = y + rowHeight;

			// 6 bis. Ce qui se recouvre encore est retreci. Deux tuiles trop
			// proches dans la carte (surface non developpable, branches du
			// depliage qui se rejoignent mal) se marchaient dessus : le contour
			// de l'une etait trace dans l'autre, un trait fantome. On reduit
			// alors les deux autour de leur centre, juste assez pour qu'elles se
			// touchent sans se recouvrir : chacune garde son propre contour, a
			// ses propres bords, et le motif y est a peine plus serre. Entre
			// voisines liees, la mesure est l'ecart attendu, pris dans sa
			// direction ; entre les autres, la somme des rayons (LooseRoom).
			var scale = new float[tiles];
			var flat = new Vector2[tiles];
			var span = 1.5f * pitch;
			var head = new Dictionary<long, int>(tiles);
			var next = new int[tiles];
			for (var k = 0; k < tiles; k++) {
				scale[k] = 1f;
				flat[k] = offset[sheet[k]] + pos[k];
				var key = Cell2(flat[k], span);
				int first;
				next[k] = head.TryGetValue(key, out first) ? first : -1;
				head[key] = k;
			}
			for (var k = 0; k < tiles; k++) {
				int cx = Mathf.FloorToInt(flat[k].x / span), cy = Mathf.FloorToInt(flat[k].y / span);
				for (var dx = -1; dx <= 1; dx++) {
					for (var dy = -1; dy <= 1; dy++) {
						int j;
						if (!head.TryGetValue(((long)(cx + dx) << 32) ^ ((cy + dy) & 0xffffffffL), out j)) {
							continue;
						}
						for (; j >= 0; j = next[j]) {
							if (j <= k) {
								continue;
							}
							var a = flat[j] - flat[k];
							var l = linkStart[k];
							while (l < linkStart[k + 1] && linkTo[l] != j) {
								l++;
							}
							var reachSum = radius[k] + radius[j];
							var ratio = l < linkStart[k + 1]
								? Mathf.Min(Vector2.Dot(a, linkOffset[l]) / linkOffset[l].sqrMagnitude,
									a.magnitude / (LinkedRoom * reachSum))
								: a.magnitude / (LooseRoom * reachSum);
							if (ratio < 1f) {
								ratio = Mathf.Max(ratio, MinScale);
								scale[k] = Mathf.Min(scale[k], ratio);
								scale[j] = Mathf.Min(scale[j], ratio);
							}
						}
					}
				}
			}
			var shrunk = 0;
			var smallest = 1f;
			for (var k = 0; k < tiles; k++) {
				if (scale[k] < 0.95f) {
					shrunk++;
				}
				smallest = Mathf.Min(smallest, scale[k]);
			}

			// 7. Tuile de chaque sommet : la sienne ; pour le reste, la plus
			// proche du centre de sa composante (flanc, tuile partielle, triangle
			// ou quad isole du ruban carbone : pose d'un bloc, sinon il s'etire
			// entre deux feuillets) ou du sommet lui-meme (grande face de
			// remplissage).
			var compTile = new int[nc];
			for (var c = 0; c < nc; c++) {
				compTile[c] = tileOf[c];
				if (tileOf[c] < 0 && (cEdge[c] <= 2f * pitch || cTris[c] <= 2)) {
					compTile[c] = grid.NearestTo(tCenter, cCenter[c], 3);
				}
			}
			var ppm = Mathf.Min(TexelsPerTile / pitch, (MaxSize - 2 * Margin) / Mathf.Max(width, height));
			var w = (Mathf.CeilToInt(width * ppm) + 2 * Margin + 3) & ~3;
			var h = (Mathf.CeilToInt(height * ppm) + 2 * Margin + 3) & ~3;
			var chartUv = new Vector2[nv];
			var texel = new Vector2[nv];      // position en texels de la texture de base
			for (var i = 0; i < nv; i++) {
				var c = compOf[i];
				if (c < 0) {
					continue;
				}
				var k = compTile[c];
				if (k < 0 && tileOf[c] < 0 && cEdge[c] > 2f * pitch) {
					k = grid.NearestTo(tCenter, verts[i], 3);
				}
				if (k < 0) {
					continue;   // loin de toute tuile : coin vide de la carte
				}
				var q = verts[i] - tCenter[k];
				var m = offset[sheet[k]] + pos[k] + scale[k] * new Vector2(Vector3.Dot(q, e1[k]), Vector3.Dot(q, e2[k]));
				texel[i] = new Vector2(m.x * ppm + Margin, m.y * ppm + Margin);
				chartUv[i] = new Vector2(texel[i].x / w, texel[i].y / h);
			}

			// 8. Contours des tuiles : aretes qui n'appartiennent qu'a un triangle.
			var edgeKeys = new long[3 * nt];
			var edges = 0;
			for (var t = 0; t < nt; t++) {
				int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
				if (tileOf[compOf[i0]] < 0) {
					continue;
				}
				edgeKeys[edges++] = EdgeKey(weld[i0], weld[i1], nv);
				edgeKeys[edges++] = EdgeKey(weld[i1], weld[i2], nv);
				edgeKeys[edges++] = EdgeKey(weld[i2], weld[i0], nv);
			}
			Array.Sort(edgeKeys, 0, edges);

			// 9. Les deux textures.
			var basePixels = new byte[w * h];
			for (var i = 0; i < basePixels.Length; i++) {
				basePixels[i] = BaseDark;
			}
			int sw = w / 2, sh = h / 2;
			var seamRaw = new float[sw * sh];
			var outline = 0;
			for (var i = 0; i < edges;) {
				var j = i + 1;
				while (j < edges && edgeKeys[j] == edgeKeys[i]) {
					j++;
				}
				if (j - i == 1) {
					var a = texel[(int)(edgeKeys[i] / nv)];
					var b = texel[(int)(edgeKeys[i] % nv)];
					DrawLine(basePixels, w, h, a, b, 0.75f, BaseDark, BaseLight);
					DrawLine(seamRaw, sw, sh, a * 0.5f, b * 0.5f, 0.5f);
					outline++;
				}
				i = j;
			}
			// Intensite des traits : celle qui donne a la carte, sur les tuiles,
			// la densite moyenne de la carte du Starship SEP. Mesuree et non
			// calculee : deux tuiles voisines tracent chacune leur bord, et selon
			// la largeur du joint ces deux traits se confondent ou non.
			var covered = 0.0;
			for (var i = 0; i < seamRaw.Length; i++) {
				covered += seamRaw[i];
			}
			var tiledTexels = tiledArea * ppm * ppm * 0.25f;
			var gain = covered > 0.0 ? Mathf.Clamp01(SeamDensity * tiledTexels / (float)covered) : 1f;
			var seamPixels = Soften(seamRaw, sw, sh, gain);

			var chart = new LosketTileChart {
				Tiles = tiles,
				Sheets = sheets,
				Pitch = pitch,
				seamTexelsPerUnit = 0.5f * ppm,
			};
			chart.Mesh = UnityEngine.Object.Instantiate(source);
			chart.Mesh.name = "losketTileChart";
			chart.Mesh.uv = chartUv;
			chart.Base = Upload(basePixels, w, h, "losketTileBase:" + source.name);
			chart.Seam = Upload(seamPixels, sw, sh, "losketTileSeam:" + source.name);

			var perTile = pitch * ppm;
			LosketBootstrap.Log("Carte de tuiles pour '" + source.name + "' : " + tiles + " tuiles de " +
				(100f * pitch).ToString("F0") + " cm, " + sheets + " feuillet(s), voisines decalees de plus de 5 % du pas : " +
				(100f * shiftedBefore).ToString("F1") + " % puis " + (100f * shiftedAfter).ToString("F1") +
				" % apres repartition (au pire " + (100f * before).ToString("F0") + " % puis " +
				(100f * after).ToString("F0") + " %), " + shrunk + " tuiles retrecies de plus de 5 % (jusqu'a " +
				(100f * (1f - smallest)).ToString("F0") + " %), " + outline + " aretes, " +
				w + "x" + h + " (" + perTile.ToString("F0") + " texels par tuile), " +
				((Time.realtimeSinceStartup - started) * 1000f).ToString("F0") + " ms" +
				(perTile < MinTexelsPerTile
					? " - bouclier trop grand pour la carte, joints peu lisibles" : ""));
			return chart;
		}

		private struct WeldKey : IEquatable<WeldKey>
		{
			public int X, Y, Z, U, V;

			public bool Equals(WeldKey o)
			{
				return X == o.X && Y == o.Y && Z == o.Z && U == o.U && V == o.V;
			}

			public override bool Equals(object o)
			{
				return o is WeldKey && Equals((WeldKey)o);
			}

			public override int GetHashCode()
			{
				unchecked {
					return (((X * 73856093) ^ (Y * 19349663)) ^ (Z * 83492791)) * 31 + U * 7919 + V;
				}
			}
		}

		/// <summary>
		/// Pour chaque sommet, celui qui le represente : le premier sommet au
		/// meme endroit (0,25 mm) avec les memes UV. Les UV separent deux
		/// tuiles qui se touchent, chacune ayant sa case d'atlas. Seuls les
		/// triangles aux UV etendus comptent : un flanc partage ses sommets
		/// avec le bord du dessus, et n'est pas la tuile.
		/// </summary>
		private static int[] Weld(Vector3[] verts, Vector2[] uvs, int[] tris, int tileTris)
		{
			var weld = new int[verts.Length];
			for (var i = 0; i < weld.Length; i++) {
				weld[i] = i;
			}
			var seen = new bool[verts.Length];
			var first = new Dictionary<WeldKey, int>();
			for (var t = 0; t < tileTris; t++) {
				Vector2 u0 = uvs[tris[3 * t]], a = uvs[tris[3 * t + 1]] - u0, b = uvs[tris[3 * t + 2]] - u0;
				if (Mathf.Abs(a.x * b.y - a.y * b.x) < 1e-9f) {
					continue;
				}
				for (var k = 0; k < 3; k++) {
					var i = tris[3 * t + k];
					if (seen[i]) {
						continue;
					}
					seen[i] = true;
					var key = new WeldKey {
						X = Mathf.RoundToInt(verts[i].x * 4000f),
						Y = Mathf.RoundToInt(verts[i].y * 4000f),
						Z = Mathf.RoundToInt(verts[i].z * 4000f),
						U = Mathf.RoundToInt(uvs[i].x * 2048f),
						V = Mathf.RoundToInt(uvs[i].y * 2048f),
					};
					int j;
					if (first.TryGetValue(key, out j)) {
						weld[i] = j;
					} else {
						first[key] = i;
					}
				}
			}
			return weld;
		}

		/// <summary>Triangles du maillage, ceux des tuiles d'abord (tileTris
		/// triangles), puis les bordures carbone, les joints et le dos. Le
		/// carbone n'est pas carrele : c'est un ruban continu de triangles
		/// isoles, dont chacun passerait pour une tuile. Comme les joints, il
		/// suit la tuile la plus proche, et les coulures s'y prolongent. La nappe de
		/// lueur est laissee de cote : elle repete les triangles des tuiles, et
		/// une arete vue deux fois n'est plus un bord (carte sans joints).</summary>
		private static int[] Triangles(Mesh source, LosketTiledShield.TileLayout layout, out int tileTris)
		{
			var result = new List<int>();
			for (var s = 0; s < layout.Bins; s++) {
				result.AddRange(source.GetTriangles(s));
			}
			tileTris = result.Count / 3;
			for (var s = 0; s < layout.Carbon; s++) {
				result.AddRange(source.GetTriangles(layout.Bins + 2 + s));
			}
			for (var s = layout.Bins; s < Mathf.Min(layout.Bins + 2, layout.Surface); s++) {
				result.AddRange(source.GetTriangles(s));
			}
			return result.ToArray();
		}

		private static int Find(int[] parent, int i)
		{
			while (parent[i] != i) {
				parent[i] = parent[parent[i]];
				i = parent[i];
			}
			return i;
		}

		private static long EdgeKey(int a, int b, int n)
		{
			return a < b ? (long)a * n + b : (long)b * n + a;
		}

		/// <summary>Repere tangent quelconque, stable, d'une normale.</summary>
		private static void Frame(Vector3 n, out Vector3 e1, out Vector3 e2)
		{
			var a = Mathf.Abs(n.x) < 0.9f ? Vector3.right : Vector3.up;
			e1 = Vector3.Cross(n, a).normalized;
			e2 = Vector3.Cross(n, e1);
		}

		/// <summary>Transport du repere d'une tuile a sa voisine : la plus petite
		/// rotation qui amene une normale sur l'autre, puis remise dans le plan.</summary>
		private static void Transport(Vector3 e1, Vector3 from, Vector3 to, out Vector3 f1, out Vector3 f2)
		{
			var v = Quaternion.FromToRotation(from, to) * e1;
			v -= to * Vector3.Dot(v, to);
			var l = v.magnitude;
			if (l < 1e-5f) {
				Frame(to, out f1, out f2);
				return;
			}
			f1 = v / l;
			f2 = Vector3.Cross(to, f1);
		}

		/// <summary>Ecart du centre de la tuile from a celui de sa voisine k,
		/// dans le repere du feuillet : lu a moitie dans le repere de l'une et
		/// a moitie dans celui de l'autre (f1, f2 : le repere transporte), ce
		/// qui deplie le pli eventuel entre les deux.</summary>
		private static Vector2 Offset(int from, int k, Vector3[] center, Vector3[] normal,
			Vector3 e1, Vector3 e2, out Vector3 f1, out Vector3 f2)
		{
			Transport(e1, normal[from], normal[k], out f1, out f2);
			var d = center[k] - center[from];
			return new Vector2(
				0.5f * (Vector3.Dot(d, e1) + Vector3.Dot(d, f1)),
				0.5f * (Vector3.Dot(d, e2) + Vector3.Dot(d, f2)));
		}

		/// <summary>
		/// Repartition de l'erreur de depliage : chaque tuile est remise a la
		/// moyenne des places que lui donnent ses voisines (la place de la
		/// voisine moins l'ecart que cette tuile mesure vers elle). Passes de
		/// Gauss-Seidel, sur place : elles minimisent la somme des carres des
		/// decalages entre voisines.
		/// </summary>
		private static void Relax(Vector2[] pos, int[] linkStart, List<int> linkTo, List<Vector2> linkOffset,
			int passes)
		{
			var tiles = pos.Length;
			for (var pass = 0; pass < passes; pass++) {
				// Un sens puis l'autre : l'erreur ne derive pas d'un seul cote.
				var forward = (pass & 1) == 0;
				for (var step = 0; step < tiles; step++) {
					var k = forward ? step : tiles - 1 - step;
					int a = linkStart[k], b = linkStart[k + 1];
					if (b == a) {
						continue;
					}
					var sum = Vector2.zero;
					for (var l = a; l < b; l++) {
						sum += pos[linkTo[l]] - linkOffset[l];
					}
					pos[k] = sum / (b - a);
				}
			}
		}

		/// <summary>Part des liens ou la voisine est a plus de 5 % d'un pas de
		/// la place attendue, et pire decalage (en part du pas).</summary>
		private static float Misfit(Vector2[] pos, int[] linkStart, List<int> linkTo, List<Vector2> linkOffset,
			float pitch, out float worst)
		{
			worst = 0f;
			var shifted = 0;
			for (var k = 0; k < pos.Length; k++) {
				for (var l = linkStart[k]; l < linkStart[k + 1]; l++) {
					var gap = (pos[linkTo[l]] - pos[k] - linkOffset[l]).magnitude / pitch;
					worst = Mathf.Max(worst, gap);
					if (gap > 0.05f) {
						shifted++;
					}
				}
			}
			return linkTo.Count > 0 ? shifted / (float)linkTo.Count : 0f;
		}

		private static long Cell2(Vector2 p, float size)
		{
			long cx = Mathf.FloorToInt(p.x / size), cy = Mathf.FloorToInt(p.y / size);
			return (cx << 32) ^ (cy & 0xffffffffL);
		}

		/// <summary>Vrai si une tuile deja posee, et qui n'est pas une voisine de
		/// la tuile k sur la coque, se trouve a moins de clear de p dans la
		/// carte (grille a cases de taille cell).</summary>
		private static bool Occupied(Dictionary<long, int> occupied, Vector2[] pos, Vector3[] center, int k,
			Vector2 p, float cell, float clear, float reach)
		{
			int cx = Mathf.FloorToInt(p.x / cell), cy = Mathf.FloorToInt(p.y / cell);
			var range = Mathf.CeilToInt(clear / cell);
			for (var dx = -range; dx <= range; dx++) {
				for (var dy = -range; dy <= range; dy++) {
					int j;
					var key = ((long)(cx + dx) << 32) ^ ((cy + dy) & 0xffffffffL);
					if (occupied.TryGetValue(key, out j) && (pos[j] - p).sqrMagnitude < clear * clear &&
					    (center[j] - center[k]).sqrMagnitude > reach * reach) {
						return true;
					}
				}
			}
			return false;
		}

		// --- Trace ---------------------------------------------------------

		/// <summary>Trait anticrenele dans la texture de base : la valeur monte
		/// de dark a light a proportion de la couverture du texel.</summary>
		private static void DrawLine(byte[] pixels, int w, int h, Vector2 a, Vector2 b, float halfWidth,
			byte dark, byte light)
		{
			Vector2 d = b - a;
			var steep = Mathf.Abs(d.y) > Mathf.Abs(d.x);
			var len = d.magnitude;
			if (len < 1e-4f) {
				return;
			}
			// Epaisseur mesuree le long de l'axe mineur.
			var across = len / Mathf.Max(Mathf.Abs(steep ? d.y : d.x), 1e-4f);
			var half = halfWidth * across;
			float u0 = steep ? a.y : a.x, u1 = steep ? b.y : b.x;
			float v0 = steep ? a.x : a.y, v1 = steep ? b.x : b.y;
			if (u0 > u1) {
				var t = u0; u0 = u1; u1 = t;
				t = v0; v0 = v1; v1 = t;
			}
			var slope = (v1 - v0) / Mathf.Max(u1 - u0, 1e-4f);
			int first = Mathf.Max(0, Mathf.FloorToInt(u0)), last = Mathf.Min((steep ? h : w) - 1, Mathf.FloorToInt(u1));
			var limit = steep ? w : h;
			for (var u = first; u <= last; u++) {
				var along = Mathf.Clamp(u + 0.5f, u0, u1);
				var v = v0 + (along - u0) * slope;
				var ends = Mathf.Clamp01(Mathf.Min(u + 1f, u1) - Mathf.Max(u, u0));
				int from = Mathf.FloorToInt(v - half - 0.5f), to = Mathf.FloorToInt(v + half + 0.5f);
				for (var k = from; k <= to; k++) {
					if (k < 0 || k >= limit) {
						continue;
					}
					var cover = Mathf.Clamp01(half + 0.5f - Mathf.Abs(k + 0.5f - v)) * ends;
					if (cover <= 0f) {
						continue;
					}
					var index = steep ? u * w + k : k * w + u;
					var value = (byte)(dark + (light - dark) * Mathf.Min(1f, cover));
					if (value > pixels[index]) {
						pixels[index] = value;
					}
				}
			}
		}

		/// <summary>Le meme trait dans la carte de joints, en couverture 0..1.</summary>
		private static void DrawLine(float[] pixels, int w, int h, Vector2 a, Vector2 b, float halfWidth)
		{
			Vector2 d = b - a;
			var steep = Mathf.Abs(d.y) > Mathf.Abs(d.x);
			var len = d.magnitude;
			if (len < 1e-4f) {
				return;
			}
			var across = len / Mathf.Max(Mathf.Abs(steep ? d.y : d.x), 1e-4f);
			var half = halfWidth * across;
			float u0 = steep ? a.y : a.x, u1 = steep ? b.y : b.x;
			float v0 = steep ? a.x : a.y, v1 = steep ? b.x : b.y;
			if (u0 > u1) {
				var t = u0; u0 = u1; u1 = t;
				t = v0; v0 = v1; v1 = t;
			}
			var slope = (v1 - v0) / Mathf.Max(u1 - u0, 1e-4f);
			int first = Mathf.Max(0, Mathf.FloorToInt(u0)), last = Mathf.Min((steep ? h : w) - 1, Mathf.FloorToInt(u1));
			var limit = steep ? w : h;
			for (var u = first; u <= last; u++) {
				var along = Mathf.Clamp(u + 0.5f, u0, u1);
				var v = v0 + (along - u0) * slope;
				var ends = Mathf.Clamp01(Mathf.Min(u + 1f, u1) - Mathf.Max(u, u0));
				int from = Mathf.FloorToInt(v - half - 0.5f), to = Mathf.FloorToInt(v + half + 0.5f);
				for (var k = from; k <= to; k++) {
					if (k < 0 || k >= limit) {
						continue;
					}
					var cover = Mathf.Clamp01(half + 0.5f - Mathf.Abs(k + 0.5f - v)) * ends;
					var index = steep ? u * w + k : k * w + u;
					if (cover > pixels[index]) {
						pixels[index] = cover;
					}
				}
			}
		}

		/// <summary>Lissage de la carte : la tente 3x3 de la passe 2 de
		/// Losket/SeamMap (une oblique d'un texel ne se lit plus en chapelet
		/// une fois agrandie), puis mise a l'intensite voulue.</summary>
		private static byte[] Soften(float[] raw, int w, int h, float gain)
		{
			var tmp = new float[raw.Length];
			for (var y = 0; y < h; y++) {
				var row = y * w;
				for (var x = 0; x < w; x++) {
					var l = raw[row + Mathf.Max(x - 1, 0)];
					var r = raw[row + Mathf.Min(x + 1, w - 1)];
					tmp[row + x] = 0.25f * (l + r) + 0.5f * raw[row + x];
				}
			}
			var result = new byte[raw.Length];
			var scale = 255f * gain;
			for (var y = 0; y < h; y++) {
				int up = Mathf.Min(y + 1, h - 1) * w, down = Mathf.Max(y - 1, 0) * w, row = y * w;
				for (var x = 0; x < w; x++) {
					var v = 0.25f * (tmp[up + x] + tmp[down + x]) + 0.5f * tmp[row + x];
					result[row + x] = (byte)Mathf.Min(255f, v * scale + 0.5f);
				}
			}
			return result;
		}

		/// <summary>Texture d'un canal, lineaire, avec mipmaps, rendue au GPU.</summary>
		private static Texture2D Upload(byte[] pixels, int w, int h, string name)
		{
			Texture2D tex;
			if (SystemInfo.SupportsTextureFormat(TextureFormat.R8)) {
				tex = new Texture2D(w, h, TextureFormat.R8, true, true);
				tex.LoadRawTextureData(Pad(pixels, w, h, 1));
			} else {
				// Repli : rouge seul dans une texture a trois canaux.
				var rgb = new byte[w * h * 3];
				for (var i = 0; i < pixels.Length; i++) {
					rgb[3 * i] = pixels[i];
				}
				tex = new Texture2D(w, h, TextureFormat.RGB24, true, true);
				tex.LoadRawTextureData(Pad(rgb, w, h, 3));
			}
			tex.name = name;
			tex.wrapMode = TextureWrapMode.Clamp;
			tex.filterMode = FilterMode.Trilinear;
			tex.Apply(true, true);
			return tex;
		}

		/// <summary>LoadRawTextureData veut tous les niveaux de mip : le niveau 0
		/// suivi de zeros, que Apply(true) recalcule.</summary>
		private static byte[] Pad(byte[] level0, int w, int h, int channels)
		{
			long size = 0;
			int mw = w, mh = h;
			while (true) {
				size += (long)mw * mh * channels;
				if (mw == 1 && mh == 1) {
					break;
				}
				mw = Mathf.Max(1, mw >> 1);
				mh = Mathf.Max(1, mh >> 1);
			}
			var data = new byte[size];
			Buffer.BlockCopy(level0, 0, data, 0, level0.Length);
			return data;
		}

		// --- Structures de travail ------------------------------------------------

		/// <summary>Grille de hachage 3D sur des points : voisinage en temps
		/// constant.</summary>
		private sealed class Grid
		{
			public readonly float Cell;
			private readonly Dictionary<long, int> head = new Dictionary<long, int>();
			private readonly int[] next;

			public Grid(Vector3[] points, float cell)
			{
				Cell = Mathf.Max(cell, 1e-4f);
				next = new int[points.Length];
				for (var i = 0; i < points.Length; i++) {
					var key = Key(Coord(points[i].x), Coord(points[i].y), Coord(points[i].z));
					int first;
					next[i] = head.TryGetValue(key, out first) ? first : -1;
					head[key] = i;
				}
			}

			private int Coord(float v)
			{
				return Mathf.FloorToInt(v / Cell);
			}

			private static long Key(int x, int y, int z)
			{
				return ((long)(x & 0x1fffff) << 42) | ((long)(y & 0x1fffff) << 21) | (long)(z & 0x1fffff);
			}

			/// <summary>Distance du point k au plus proche autre point, dans les
			/// 27 cases autour de lui ; float.MaxValue s'il est seul.</summary>
			public float NearestOther(Vector3[] points, int k)
			{
				var p = points[k];
				int cx = Coord(p.x), cy = Coord(p.y), cz = Coord(p.z);
				var best = float.MaxValue;
				for (var dx = -1; dx <= 1; dx++) {
					for (var dy = -1; dy <= 1; dy++) {
						for (var dz = -1; dz <= 1; dz++) {
							int i;
							if (!head.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out i)) {
								continue;
							}
							for (; i >= 0; i = next[i]) {
								if (i != k) {
									best = Mathf.Min(best, (points[i] - p).sqrMagnitude);
								}
							}
						}
					}
				}
				return best < float.MaxValue ? Mathf.Sqrt(best) : best;
			}

			/// <summary>Points a moins de radius du point k (radius au plus Cell).</summary>
			public void Near(Vector3[] points, int k, float radius, List<int> result)
			{
				result.Clear();
				var p = points[k];
				int cx = Coord(p.x), cy = Coord(p.y), cz = Coord(p.z);
				var r2 = radius * radius;
				for (var dx = -1; dx <= 1; dx++) {
					for (var dy = -1; dy <= 1; dy++) {
						for (var dz = -1; dz <= 1; dz++) {
							int i;
							if (!head.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out i)) {
								continue;
							}
							for (; i >= 0; i = next[i]) {
								if (i != k && (points[i] - p).sqrMagnitude <= r2) {
									result.Add(i);
								}
							}
						}
					}
				}
			}

			/// <summary>Point le plus proche de p, cherche jusqu'a rings cases
			/// de distance ; -1 s'il n'y en a pas.</summary>
			public int NearestTo(Vector3[] points, Vector3 p, int rings)
			{
				int cx = Coord(p.x), cy = Coord(p.y), cz = Coord(p.z);
				var best = -1;
				var bestD = float.MaxValue;
				for (var ring = 1; ring <= rings; ring++) {
					for (var dx = -ring; dx <= ring; dx++) {
						for (var dy = -ring; dy <= ring; dy++) {
							for (var dz = -ring; dz <= ring; dz++) {
								// Seulement la coquille de ce rang, sauf au
								// premier qui prend aussi le coeur.
								if (ring > 1 && Mathf.Abs(dx) < ring && Mathf.Abs(dy) < ring && Mathf.Abs(dz) < ring) {
									continue;
								}
								int i;
								if (!head.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out i)) {
									continue;
								}
								for (; i >= 0; i = next[i]) {
									var d = (points[i] - p).sqrMagnitude;
									if (d < bestD) {
										bestD = d;
										best = i;
									}
								}
							}
						}
					}
					// Un point trouve a ce rang est le plus proche si rien de
					// plus pres ne peut se cacher au rang suivant.
					if (best >= 0 && bestD <= ring * Cell * ring * Cell) {
						break;
					}
				}
				return best;
			}
		}

		/// <summary>Tas binaire (distance, tuile, tuile d'ou l'on vient).</summary>
		private sealed class Heap
		{
			private float[] dist = new float[256];
			private int[] tile = new int[256];
			private int[] from = new int[256];
			public int Count { get; private set; }

			public void Clear()
			{
				Count = 0;
			}

			public void Push(float d, int t, int f)
			{
				if (Count == dist.Length) {
					Array.Resize(ref dist, Count * 2);
					Array.Resize(ref tile, Count * 2);
					Array.Resize(ref from, Count * 2);
				}
				var i = Count++;
				while (i > 0) {
					var p = (i - 1) >> 1;
					if (dist[p] <= d) {
						break;
					}
					dist[i] = dist[p];
					tile[i] = tile[p];
					from[i] = from[p];
					i = p;
				}
				dist[i] = d;
				tile[i] = t;
				from[i] = f;
			}

			public void Pop(out float d, out int t, out int f)
			{
				d = dist[0];
				t = tile[0];
				f = from[0];
				var n = --Count;
				if (n == 0) {
					return;
				}
				float ld = dist[n];
				int lt = tile[n], lf = from[n];
				var i = 0;
				while (true) {
					var c = 2 * i + 1;
					if (c >= n) {
						break;
					}
					if (c + 1 < n && dist[c + 1] < dist[c]) {
						c++;
					}
					if (dist[c] >= ld) {
						break;
					}
					dist[i] = dist[c];
					tile[i] = tile[c];
					from[i] = from[c];
					i = c;
				}
				dist[i] = ld;
				tile[i] = lt;
				from[i] = lf;
			}
		}
	}
}
