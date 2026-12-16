using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Losket
{
	/// <summary>
	/// Ombre de brulure en vol : ce qu'une piece abrite du flux reste propre, a
	/// sa silhouette. Meme carte de profondeur que l'apercu de l'editeur
	/// (LosketFlowShadow, LosketFlowMap), mais un depot ne doit jamais dependre
	/// de l'etat courant du vaisseau : la carte est donc CAPTUREE pendant la
	/// rentree puis FIGEE.
	///
	/// Capture. Tant qu'un vaisseau chauffe (ModuleLosketBurn.FixedUpdate le
	/// signale avec son flux), sa carte est refaite toutes les secondes et
	/// demie : le vaisseau tel qu'il est, vu depuis la direction moyenne du
	/// flux qu'il a recu (celle qui oriente deja la brulure de chaque piece).
	/// Une piece ne prend la nouvelle carte que si le flux du moment vaut au
	/// moins Keep fois le plus fort qu'elle ait connu : l'ombre est celle du
	/// plus fort de la chauffe. Passe ce moment, plus rien ne bouge : ni un
	/// largage, ni un changement d'attitude, ni un parachute ne la changent.
	///
	/// Chaque piece garde ce qu'il lui faut pour relire sa carte (identifiant,
	/// transformation de SON espace motif vers la carte, etendue), si bien que
	/// des pieces separees depuis, ou amarrees a un autre vaisseau, gardent
	/// leur ombre. Quand un vaisseau change de composition pendant la chauffe,
	/// sa carte en cours est figee pour les pieces parties et une nouvelle
	/// commence pour celles qui restent.
	///
	/// Conservation. Une carte en cours est une texture de rendu ; figee, elle
	/// est relue du GPU et empaquetee sur 16 bits (LosketFlowMap). Elle est
	/// ecrite en PNG dans saves/[partie]/Losket/Shadows/[identifiant].png au
	/// moment ou une piece qui la porte est enregistree (ModuleLosketBurn.
	/// OnSave) : le fichier existe donc toujours quand une sauvegarde le
	/// designe. Un fichier manquant n'est pas une erreur, la piece brule
	/// seulement sans ombre portee, comme avant cette fonction.
	/// </summary>
	[KSPAddon(KSPAddon.Startup.Flight, false)]
	public class LosketFlightShadow : MonoBehaviour
	{
		/// <summary>Une carte d'ombre en memoire.</summary>
		public class Map
		{
			public string Id;
			/// <summary>La texture a donner au shader ; null si la carte est
			/// perdue (fichier absent).</summary>
			public Texture Texture;
			/// <summary>Faux : texture de rendu en flottants (carte en cours).
			/// Vrai : texture empaquetee sur 16 bits (carte figee).</summary>
			public bool Packed;

			internal RenderTexture Live;
			/// <summary>Carte empaquetee pas encore ecrite sur disque.</summary>
			internal byte[] Bytes;
			/// <summary>Profondeur maximale (m), echelle de l'empaquetage.</summary>
			internal float Range;
			internal bool Dirty;
		}

		private class Capture
		{
			public Vessel Vessel;
			public float Flux;
			public float LastReport;
			public float NextRender;
			public int PartCount;
			public bool Modified;
			public Map Map;
			/// <summary>Liste de commandes propre a cette capture.</summary>
			public CommandBuffer Buffer;
			public bool RejectedLogged;
		}

		/// <summary>Cote de la carte de vol, en texels : 3 cm par texel sur un
		/// vaisseau de 30 m, 2 Mo en memoire une fois figee.</summary>
		private const int Size = 1024;
		/// <summary>Part du plus fort flux connu d'une piece au-dessus de
		/// laquelle elle prend encore une nouvelle carte.</summary>
		private const float Keep = 0.75f;
		private const float RefreshSeconds = 1.5f;
		/// <summary>Sans signal de chauffe pendant ce temps, la capture est close.</summary>
		private const float QuietSeconds = 4f;
		private const float SweepSeconds = 30f;
		/// <summary>Angle sous lequel le flux se referme derriere un obstacle,
		/// celui du curseur de l'apercu a sa valeur par defaut.</summary>
		public const float ClosingAngle = 11f;

		private static LosketFlightShadow instance;

		private readonly Dictionary<string, Map> maps = new Dictionary<string, Map>();
		private readonly List<Capture> captures = new List<Capture>();
		private readonly List<ModuleLosketBurn> modules = new List<ModuleLosketBurn>();
		private readonly List<Renderer> casters = new List<Renderer>();
		private readonly List<Renderer> scratch = new List<Renderer>();
		private readonly List<Renderer> rejected = new List<Renderer>();
		private readonly HashSet<string> referenced = new HashSet<string>();
		private readonly List<string> doomed = new List<string>();
		private float nextSweep;
		private int renderedFrame = -1;
		private bool unsupportedLogged;
		private bool writeFailedLogged;

		private void Awake()
		{
			instance = this;
			GameEvents.onVesselWasModified.Add(OnVesselModified);
		}

		private void OnDestroy()
		{
			GameEvents.onVesselWasModified.Remove(OnVesselModified);
			// Le jeu enregistre avant de quitter la scene, donc tout est deja
			// ecrit ; ce qui resterait l'est ici, par precaution.
			foreach (var pair in maps) {
				var map = pair.Value;
				if (map == null) {
					continue;
				}
				if (map.Dirty) {
					Write(map);
				}
				Discard(map);
			}
			maps.Clear();
			for (var i = 0; i < captures.Count; i++) {
				Close(captures[i]);
			}
			captures.Clear();
			if (instance == this) {
				instance = null;
			}
		}

		private void OnVesselModified(Vessel vessel)
		{
			for (var i = 0; i < captures.Count; i++) {
				if (captures[i].Vessel == vessel) {
					captures[i].Modified = true;
				}
			}
		}

		// --- Ce que les pieces appellent ---

		/// <summary>Le vaisseau chauffe, sous ce flux (W/m2). Appelee par chaque
		/// piece qui accumule, a chaque pas de physique.</summary>
		public static void ReportHeating(Vessel vessel, float flux)
		{
			var self = instance;
			if (self == null || vessel == null) {
				return;
			}
			Capture capture = null;
			var list = self.captures;
			for (var i = 0; i < list.Count; i++) {
				if (list[i].Vessel == vessel) {
					capture = list[i];
					break;
				}
			}
			if (capture == null) {
				capture = new Capture { Vessel = vessel, PartCount = vessel.parts.Count };
				list.Add(capture);
			}
			capture.Flux = flux;
			capture.LastReport = Time.time;
		}

		/// <summary>La carte de cet identifiant, chargee du disque au besoin.
		/// Null si elle n'existe pas ou plus.</summary>
		public static Map Find(string id)
		{
			var self = instance;
			if (self == null || string.IsNullOrEmpty(id)) {
				return null;
			}
			Map map;
			if (!self.maps.TryGetValue(id, out map)) {
				map = Load(id);
				self.maps[id] = map;
			}
			return map;
		}

		/// <summary>Ecrit la carte sur disque si elle ne l'est pas. Appelee quand
		/// une piece qui la porte est enregistree.</summary>
		public static void Flush(string id)
		{
			var self = instance;
			Map map;
			if (self != null && !string.IsNullOrEmpty(id) &&
			    self.maps.TryGetValue(id, out map) && map != null && map.Dirty) {
				self.Write(map);
			}
		}

		// --- Capture ---

		private void Update()
		{
			var now = Time.time;
			if (now >= nextSweep) {
				nextSweep = now + SweepSeconds;
				Sweep();
			}
			if (captures.Count == 0) {
				return;
			}
			var active = LosketSettings.BurnShadow() > 0f;
			for (var i = captures.Count - 1; i >= 0; i--) {
				var c = captures[i];
				if (!active || c.Vessel == null || !c.Vessel.loaded ||
				    now - c.LastReport > QuietSeconds) {
					Freeze(c.Map);
					Close(c);
					captures.RemoveAt(i);
					continue;
				}
				if (c.Vessel.parts.Count != c.PartCount) {
					c.PartCount = c.Vessel.parts.Count;
					c.Modified = true;
				}
				if (c.Modified) {
					// Les pieces parties gardent la carte telle qu'elle est ;
					// celles qui restent en commencent une autre.
					Freeze(c.Map);
					c.Map = null;
					c.Modified = false;
					c.NextRender = 0f;
				}
				// Une seule carte par frame : les autres attendent la suivante.
				if (now >= c.NextRender && now - c.LastReport < 0.5f &&
				    renderedFrame != Time.frameCount) {
					c.NextRender = now + RefreshSeconds;
					Render(c);
				}
			}
		}

		private void Render(Capture c)
		{
			var vessel = c.Vessel;
			if (vessel.rootPart == null) {
				return;
			}
			var depthMaterial = LosketFlowShadow.DepthMaterial();
			if (depthMaterial == null) {
				return;
			}
			if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat)) {
				if (!unsupportedLogged) {
					unsupportedLogged = true;
					LosketBootstrap.LogWarning("ombre de brulure en vol indisponible : " +
						"ce GPU ne rend pas dans une texture en flottants");
				}
				return;
			}

			// Qui prend la carte, et d'ou est venu le flux : la somme des
			// directions accumulees par les pieces, ramenee dans le monde par
			// leur orientation du moment.
			var flux = c.Flux;
			var parts = vessel.parts;
			var dir = Vector3.zero;
			var reach = 0f;
			var takers = 0;
			var holderRefuses = false;
			modules.Clear();
			for (var i = 0; i < parts.Count; i++) {
				var m = parts[i] != null ? parts[i].FindModuleImplementing<ModuleLosketBurn>() : null;
				if (m == null) {
					continue;
				}
				modules.Add(m);
				if (m.BurnEnabled && m.dose > 0f) {
					dir += m.part.transform.TransformDirection(m.dirAccum);
				}
				if (flux >= Keep * m.shadowPeak) {
					takers++;
				} else if (c.Map != null && m.shadowId == c.Map.Id) {
					holderRefuses = true;
				}
			}
			if (takers == 0 || dir.sqrMagnitude < 1e-12f) {
				return;
			}
			if (holderRefuses) {
				// Une piece garde la carte en cours telle qu'elle est : on ne
				// la redessine pas sous elle.
				Freeze(c.Map);
				c.Map = null;
			}

			casters.Clear();
			var rootPosition = vessel.rootPart.transform.position;
			for (var i = 0; i < parts.Count; i++) {
				if (parts[i] == null) {
					continue;
				}
				reach = Mathf.Max(reach, (parts[i].transform.position - rootPosition).magnitude);
				LosketOverlayRig.CollectEligible(parts[i], scratch);
				casters.AddRange(scratch);
			}
			scratch.Clear();

			var map = c.Map;
			var fresh = map == null;
			if (fresh) {
				map = new Map {
					Id = Guid.NewGuid().ToString("N").Substring(0, 12),
					Live = new RenderTexture(Size, Size, 0, RenderTextureFormat.RFloat,
						RenderTextureReadWrite.Linear) {
						name = "LosketFlightShadow",
						filterMode = FilterMode.Point,
						wrapMode = TextureWrapMode.Clamp,
						useMipMap = false,
					},
				};
				map.Texture = map.Live;
			}
			if (!map.Live.IsCreated()) {
				map.Live.Create();
			}
			if (c.Buffer == null) {
				c.Buffer = new CommandBuffer { name = "Losket flight shadow" };
			}

			var root = vessel.rootPart.transform;
			Matrix4x4 fromRoot;
			Vector4 extent;
			int drawn;
			var ok = LosketFlowMap.Render(map.Live, depthMaterial, c.Buffer, casters,
				root.position, root.rotation, dir.normalized, reach + LosketFlowMap.PartReach, rejected,
				out fromRoot, out extent, out drawn);
			casters.Clear();
			if (!c.RejectedLogged && rejected.Count > 0) {
				c.RejectedLogged = true;
				LosketFlowShadow.LogRejected(rejected, vessel.vesselName);
			}
			rejected.Clear();
			renderedFrame = Time.frameCount;
			if (!ok) {
				if (fresh) {
					Discard(map);
				}
				return;
			}
			if (fresh) {
				maps[map.Id] = map;
				c.Map = map;
				LosketBootstrap.Log("ombre de brulure : carte " + map.Id + " capturee pour " +
					vessel.vesselName + " (" + drawn + " maillages, " + extent.x.ToString("0.0") +
					" x " + extent.y.ToString("0.0") + " m, profondeur " + extent.w.ToString("0.0") +
					" m, flux " + flux.ToString("0") + " W/m2)");
			}
			map.Range = extent.w;
			map.Dirty = true;

			var fromWorld = fromRoot *
				Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
			for (var i = 0; i < modules.Count; i++) {
				var m = modules[i];
				if (flux < Keep * m.shadowPeak) {
					continue;
				}
				m.EnsurePatternFrame();
				m.SetShadow(map,
					fromWorld * m.part.transform.localToWorldMatrix * m.PatternMatrix.inverse,
					extent, Mathf.Max(m.shadowPeak, flux));
			}
			modules.Clear();
		}

		/// <summary>Fin de capture : la carte quitte la texture de rendu pour
		/// une texture ordinaire, empaquetee, qui ne bougera plus.</summary>
		private void Freeze(Map map)
		{
			if (map == null || map.Live == null) {
				return;
			}
			var filled = 0;
			var bytes = map.Live.IsCreated()
				? LosketFlowMap.ReadPacked(map.Live, map.Range, out filled) : null;
			if (bytes != null && filled > 0) {
				map.Bytes = bytes;
				map.Texture = LosketFlowMap.TextureFromPacked(bytes);
				map.Packed = true;
				LosketBootstrap.Log("ombre de brulure : carte " + map.Id + " figee, " +
					(100f * filled / (Size * Size)).ToString("0") + " % de la carte couverts");
				if (!map.Dirty) {
					// Deja sur disque dans cet etat : la copie ne sert plus.
					map.Bytes = null;
				}
			} else if (bytes != null) {
				// Carte vide : le rendu a rate. Pas d'ombre pour ces pieces, et
				// rien a enregistrer.
				LosketBootstrap.LogWarning("ombre de brulure : carte " + map.Id +
					" vide au moment de la figer, abandonnee");
				map.Texture = null;
				map.Dirty = false;
			} else {
				// Contenu perdu avec le peripherique graphique : plus d'ombre
				// pour ces pieces, plutot qu'une ombre fausse.
				map.Texture = null;
				map.Dirty = false;
			}
			map.Live.Release();
			Destroy(map.Live);
			map.Live = null;
		}

		private static void Close(Capture c)
		{
			if (c.Buffer != null) {
				c.Buffer.Release();
				c.Buffer = null;
			}
		}

		// --- Disque ---

		private static string Folder
		{
			get
			{
				return Path.Combine(Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"),
					HighLogic.SaveFolder), Path.Combine("Losket", "Shadows"));
			}
		}

		private static string FilePath(string id)
		{
			return Path.Combine(Folder, id + ".png");
		}

		private void Write(Map map)
		{
			map.Dirty = false;
			try {
				var bytes = map.Bytes;
				if (bytes == null) {
					if (map.Live == null || !map.Live.IsCreated()) {
						return;
					}
					int filled;
					bytes = LosketFlowMap.ReadPacked(map.Live, map.Range, out filled);
					if (filled == 0) {
						LosketBootstrap.LogWarning("ombre de brulure : carte " + map.Id +
							" vide au moment de l'enregistrer, pas ecrite");
						return;
					}
				}
				Directory.CreateDirectory(Folder);
				File.WriteAllBytes(FilePath(map.Id), LosketFlowMap.EncodePng(bytes));
				// Une carte figee n'a plus besoin de sa copie en memoire vive.
				map.Bytes = null;
			} catch (Exception e) {
				if (!writeFailedLogged) {
					writeFailedLogged = true;
					LosketBootstrap.LogWarning("ombre de brulure : carte " + map.Id +
						" non enregistree (" + e.Message + ")");
				}
			}
		}

		private static Map Load(string id)
		{
			try {
				var path = FilePath(id);
				if (!File.Exists(path)) {
					return null;
				}
				var bytes = LosketFlowMap.DecodePng(File.ReadAllBytes(path));
				if (bytes == null) {
					LosketBootstrap.LogWarning("ombre de brulure : " + path + " illisible");
					return null;
				}
				return new Map {
					Id = id,
					Texture = LosketFlowMap.TextureFromPacked(bytes),
					Packed = true,
				};
			} catch (Exception e) {
				LosketBootstrap.LogWarning("ombre de brulure : carte " + id +
					" non chargee (" + e.Message + ")");
				return null;
			}
		}

		// --- Memoire ---

		/// <summary>Libere les cartes qu'aucune piece chargee ne porte plus
		/// (vaisseau detruit, recupere ou sorti de la zone de physique).</summary>
		private void Sweep()
		{
			if (maps.Count == 0) {
				return;
			}
			referenced.Clear();
			for (var i = 0; i < captures.Count; i++) {
				if (captures[i].Map != null) {
					referenced.Add(captures[i].Map.Id);
				}
			}
			var vessels = FlightGlobals.VesselsLoaded;
			for (var v = 0; v < vessels.Count; v++) {
				var parts = vessels[v].parts;
				for (var i = 0; i < parts.Count; i++) {
					var m = parts[i] != null ? parts[i].FindModuleImplementing<ModuleLosketBurn>() : null;
					if (m != null && m.shadowId.Length > 0) {
						referenced.Add(m.shadowId);
					}
				}
			}
			doomed.Clear();
			foreach (var pair in maps) {
				if (!referenced.Contains(pair.Key)) {
					doomed.Add(pair.Key);
				}
			}
			for (var i = 0; i < doomed.Count; i++) {
				var map = maps[doomed[i]];
				maps.Remove(doomed[i]);
				if (map == null) {
					continue;
				}
				// Pas encore ecrite : ses pieces viennent peut-etre de sortir
				// de la zone de physique, on l'ecrit avant de la lacher.
				if (map.Dirty) {
					Write(map);
				}
				Discard(map);
			}
			doomed.Clear();
			referenced.Clear();
		}

		private static void Discard(Map map)
		{
			if (map.Live != null) {
				map.Live.Release();
				Destroy(map.Live);
				map.Live = null;
			} else if (map.Texture != null) {
				Destroy(map.Texture);
			}
			map.Texture = null;
			map.Bytes = null;
		}

		/// <summary>
		/// Menage des fichiers : supprime de la partie en cours les cartes
		/// qu'aucune piece de la sauvegarde ne designe plus et qui ont plus de
		/// keepDays jours. Le delai epargne les cartes qu'une sauvegarde rapide
		/// recente designe encore ; une sauvegarde nommee plus vieille perd son
		/// ombre portee, pas sa brulure. Rend le nombre de fichiers supprimes.
		/// </summary>
		public static int CleanFiles(Game game, double keepDays)
		{
			var removed = 0;
			try {
				var folder = Folder;
				if (game == null || game.flightState == null || !Directory.Exists(folder)) {
					return 0;
				}
				var used = new HashSet<string>();
				var vessels = game.flightState.protoVessels;
				for (var v = 0; v < vessels.Count; v++) {
					var parts = vessels[v].protoPartSnapshots;
					for (var p = 0; p < parts.Count; p++) {
						var mods = parts[p].modules;
						for (var m = 0; m < mods.Count; m++) {
							if (mods[m].moduleName != "ModuleLosketBurn" || mods[m].moduleValues == null) {
								continue;
							}
							var id = mods[m].moduleValues.GetValue("shadowId");
							if (!string.IsNullOrEmpty(id)) {
								used.Add(id);
							}
						}
					}
				}
				var limit = DateTime.UtcNow.AddDays(-keepDays);
				foreach (var path in Directory.GetFiles(folder, "*.png")) {
					if (used.Contains(Path.GetFileNameWithoutExtension(path)) ||
					    File.GetLastWriteTimeUtc(path) > limit) {
						continue;
					}
					File.Delete(path);
					removed++;
				}
			} catch (Exception e) {
				LosketBootstrap.LogWarning("ombre de brulure : menage des cartes interrompu (" +
					e.Message + ")");
			}
			return removed;
		}
	}

	/// <summary>Menage des cartes d'ombre a chaque retour au centre spatial.</summary>
	[KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
	public class LosketShadowJanitor : MonoBehaviour
	{
		private void Start()
		{
			var removed = LosketFlightShadow.CleanFiles(HighLogic.CurrentGame, 7.0);
			if (removed > 0) {
				LosketBootstrap.Log("ombre de brulure : " + removed + " carte(s) orpheline(s) supprimee(s)");
			}
		}
	}
}
