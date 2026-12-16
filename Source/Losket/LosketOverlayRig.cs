using System;
using System.Collections.Generic;
using UnityEngine;

namespace Losket
{
	/// <summary>Parametres visuels pousses vers le shader d'overlay.</summary>
	public struct BurnParams
	{
		/// <summary>Direction du flux en espace monde (pointe vers le cote brule).</summary>
		public Vector3 WorldFlowDir;

		public float BurnMag;
		public float PeakTemp;

		/// <summary>Visibilite du revenu (opacite). La teinte, elle, vient
		/// toujours de PeakTemp via la LUT : c'est la physique qui colore.</summary>
		public float TemperGain;

		public float DirPower;
		public float Spread;
		public float Wrap;

		/// <summary>0 = masque directionnel ; 1 = anneau lateral (gerbe rasante
		/// du vide, cf. Apollo). Fraction de la dose deposee dans le vide.</summary>
		public float RingMask;
		public float Sharpness;
		public float Streak;
		public float NoiseScale;
		public float Pattern;
		public float Bleach;

		/// <summary>Couleur du depot : suie sombre pour la brulure, couleur du
		/// sol pour la poussiere.</summary>
		public Color DepositColor;

		/// <summary>File de rendu du materiau, 0 = celle du shader. La poussiere
		/// se rend apres la brulure (elle se depose par-dessus).</summary>
		public int RenderQueue;

		/// <summary>
		/// Repere "motif" de la piece : transformation piece -> repere du
		/// vaisseau capture au premier vol (identite dans l'editeur). Le bruit y
		/// est echantillonne, ce qui le rend continu entre pieces voisines et
		/// insensible au vol, au staging et au docking.
		/// </summary>
		public Matrix4x4 PartToPattern;

		/// <summary>
		/// Fenetre du gradient d'etalement en espace motif, a l'echelle du
		/// vaisseau, calculee et figee par le module pendant l'accumulation.
		/// Si UsePatternWindow est faux, repli sur les bornes du maillage
		/// (previsualisation, anciennes sauvegardes jamais rebrulees).
		/// </summary>
		public bool UsePatternWindow;
		public float PatternWindowMin;
		public float PatternWindowRange;

		/// <summary>
		/// Tache localisee (panache de moteur) : le depot est concentre autour
		/// d'un point d'impact donne en espace PIECE, fige au moment du depot.
		/// Desactivee pour la brulure de rentree et la poussiere.
		/// </summary>
		public bool SpotEnabled;
		public Vector3 SpotPosPart;
		public float SpotRadius;

		/// <summary>Sens de deplacement des gaz a l'impact, espace piece. La
		/// trainee s'etire de ce cote. Distinct de WorldFlowDir, qui designe
		/// les faces exposees.</summary>
		public Vector3 SpotFlowPart;

		/// <summary>Etirement de la tache vers l'aval du jet (1 = ronde).</summary>
		public float SpotStretch;

		/// <summary>Part de suie dans le depot, 0..1. Plus bas, le revenu
		/// reste visible sous la suie.</summary>
		public float SootGain;

		/// <summary>Coupe du bord de la tache, 0..1 : sous ce niveau de la
		/// gaussienne, plus rien. 0 = bord libre.</summary>
		public float SpotCut;

		/// <summary>Deformation de domaine du bruit, 0..1 : casse la grille
		/// du motif ("pixels") sans changer la taille des details. 0 = bruit
		/// d'origine (brulure de rentree, poussiere).</summary>
		public float NoiseWarp;

		/// <summary>Reflets eteints par le depot, 0..1. A 1 (suie, poussiere), la
		/// couche mate la surface a proportion de sa couverture ; a 0 (metal
		/// brule), le depot colore sans eteindre. Le revenu n'est jamais mat.
		/// N'a d'effet separe du fondu alpha qu'en rendu differe (mod Deferred),
		/// ou le shader reduit le speculaire du G-buffer.</summary>
		public float Matte;

		/// <summary>Enveloppe de depot en espace piece (voir LosketEnvelope) :
		/// hors de cette boite, rien n'est rendu.</summary>
		public bool UseEnvelope;
		public Vector3 EnvelopeMin;
		public Vector3 EnvelopeMax;

		/// <summary>Motif Tuiles (Pattern = 2) : depot blanc transporte depuis
		/// les joints lus dans la texture de base, voir docs/traces-starship.md.
		/// Taille d'une tuile en metres (cellules du tirage des fuites) ; part
		/// des joints qui fuient et des tuiles cassees (0..1) ; portee des
		/// trainees en metres ; demi-angle d'eventail en degres ; gain de
		/// l'usure des bords.</summary>
		public float TileSize;
		public float TileLeak;
		public float TileBroken;
		public float TileLength;
		public float TileFan;
		public float TileEdgeWear;

		/// <summary>Type de bouclier du motif Tuiles : 0 = vol 13, 1 = vol 15
		/// (_TileStyle dans le shader).</summary>
		public float TileStyle;

		/// <summary>Graine des tirages du motif Tuiles (_TileSeed) : propre a
		/// la piece, 0 = tirages d'origine.</summary>
		public float TileSeed;

		/// <summary>Valeurs par defaut raisonnables pour l'accumulation en vol.</summary>
		public static BurnParams Defaults()
		{
			return new BurnParams {
				WorldFlowDir = Vector3.down,
				BurnMag = 0f,
				PeakTemp = 0f,
				TemperGain = 1f,
				RingMask = 0f,
				DirPower = 1.2f,
				Spread = 2f,
				Wrap = 1.4f,
				Sharpness = 1.6f,
				Streak = 1f,
				NoiseScale = 3f,
				Pattern = 0f,
				Bleach = 0f,
				DepositColor = new Color(0.06f, 0.055f, 0.05f),
				RenderQueue = 0,
				PartToPattern = Matrix4x4.identity,
				SpotEnabled = false,
				SpotRadius = 1f,
				SpotFlowPart = Vector3.down,
				SpotStretch = 1f,
				SootGain = 1f,
				SpotCut = 0f,
				NoiseWarp = 0f,
				Matte = 1f,
				TileSize = 0.25f,
				TileLeak = 0.16f,
				TileBroken = 0.01f,
				TileLength = 1.5f,
				TileFan = 6f,
				TileEdgeWear = 1f,
			};
		}
	}

	/// <summary>
	/// Gere les overlays de brulure d'une piece : duplication des renderers de
	/// maillage (voie B) - MeshRenderer, ou SkinnedMeshRenderer sur les memes
	/// os -, reassignation des materiaux si un systeme de KSP les remplace, et
	/// poussee des parametres vers le shader.
	/// </summary>
	public class LosketOverlayRig
	{
		public const string OverlayName = "losketBurnOverlay";
		public const string DustOverlayName = "losketDustOverlay";
		public const string ExhaustOverlayName = "losketExhaustOverlay";

		/// <summary>Files de rendu, dans l'ordre des depots : la brulure de
		/// rentree garde la file du shader (Geometry+100), la marque de panache
		/// vient par-dessus, la poussiere recouvre le tout.</summary>
		public const int ExhaustQueue = 2101;
		public const int DustQueue = 2102;

		private static bool IsOverlayName(string name)
		{
			return name == OverlayName || name == DustOverlayName ||
			       name == ExhaustOverlayName;
		}

		/// <summary>Noms des deux shaders d'overlay dans le bundle. Le prefixe
		/// "Hidden/" est voulu : Real Windows recense tous les renderers d'une
		/// piece habitee pour dessiner sa coque dans un masque de vitres, et ne
		/// laisse de cote que les shaders qu'il sait ne pas etre de la coque,
		/// "Hidden/" en tete (c'est aussi le prefixe des siens). Sous l'ancien
		/// nom, nos overlays - meme maillage que la coque, dessines apres elle -
		/// y etaient peints comme de la coque pleine, par-dessus les vitres :
		/// plus aucun interieur visible des que la piece portait une marque.
		/// Le "FX" joue le meme role aupres de Procedural Tiled Heatshield, qui
		/// releve les maillages de la coque pour y poser ses tuiles et saute
		/// ceux dont le shader porte ce mot (comme les effets KSP/FX de KSP) :
		/// sans lui, il aurait pris nos overlays - ceux de ses propres tuiles
		/// compris - pour de la coque a carreler.
		/// </summary>
		public const string ForwardShaderName = "Hidden/Losket/FX/BurnOverlay";
		public const string DeferredShaderName = "Hidden/Losket/FX/BurnOverlayDeferred";

		/// <summary>Shader d'overlay "avant", null si le bundle ne l'a pas.</summary>
		public static Shader FindForwardShader()
		{
			return FindShader(ForwardShaderName);
		}

		/// <summary>Cherche un shader d'overlay, sous son ancien nom
		/// ("Losket/...") a defaut : une DLL a jour posee a cote d'un bundle qui ne
		/// l'est pas doit continuer a marquer les pieces, quitte a retrouver le
		/// defaut des vitres. Le journal dit alors de recompiler le bundle.</summary>
		private static Shader FindShader(string name)
		{
			var shader = LosketBootstrap.GetShader(name);
			if (shader != null || !LosketBootstrap.ShadersLoaded) {
				return shader;
			}
			shader = LosketBootstrap.GetShader(name.Replace("Hidden/Losket/FX/", "Losket/"));
			if (shader != null && staleBundleWarned.Add(name)) {
				LosketBootstrap.LogWarning("le bundle de shaders date d'avant le renommage en " +
					name + " : recompile-le, sinon Real Windows perd ses vitres sur les pieces marquees");
			}
			return shader;
		}

		private static readonly HashSet<string> staleBundleWarned = new HashSet<string>();

		private readonly List<Renderer> overlays = new List<Renderer>();
		private readonly List<Renderer> sources = new List<Renderer>();
		private readonly List<Material> materials = new List<Material>();
		private readonly List<Material[]> materialSlots = new List<Material[]>();
		private readonly List<Bounds> meshBounds = new List<Bounds>();

		// Tuiles en vraie geometrie (Procedural Tiled Heatshield, voir
		// LosketTiledShield et LosketTileChart). Ces tuiles appartiennent a la
		// piece "tuiles" qui les a posees, pas a la piece qu'elles couvrent et
		// sous laquelle le mod les accroche en vol : c'est le module Losket de
		// la piece "tuiles" qui les brule (sa dose, son "Affecte par", son
		// preregle), par un rig construit sur ses seuls maillages de tuiles
		// (CreateForTiles). Le rig de brulure d'une piece ordinaire les saute
		// (skipTiles) ; ceux de poussiere et de panaches les couvrent comme le
		// reste de la piece.
		// Par overlay : vrai si sa source est un maillage de tuiles, et son
		// MeshFilter, dont le maillage passe a la carte continue des tuiles
		// quand le motif Tuiles est choisi (null pour un maillage skinne).
		private readonly List<bool> tileSources = new List<bool>();
		private readonly List<MeshFilter> filters = new List<MeshFilter>();
		private bool skipTiles;

		/// <summary>Carte de joints par texture de base, pour le motif Tuiles :
		/// detecteur de lignes cuit une fois par texture (Losket/SeamMap) dans
		/// une RenderTexture avec mipmaps, partagee par toutes les pieces qui
		/// portent cette texture. Jamais liberee : les textures de pieces
		/// vivent toute la partie ; une carte pese 5,6 Mo pour une texture de
		/// 4096 (2048 au carre sur un octet, plus ses mipmaps).</summary>
		private static readonly Dictionary<Texture, RenderTexture> seamMaps =
			new Dictionary<Texture, RenderTexture>();
		/// <summary>La meme carte relue a gros grain (32 x 32 octets), pour
		/// savoir cote C# ou la texture porte des tuiles : c'est la que se
		/// tire la tuile manquante de la coulure de rouille.</summary>
		private static readonly Dictionary<Texture, byte[]> seamGrids =
			new Dictionary<Texture, byte[]>();
		private static Material seamMapMaterial;
		private static bool seamMapUnavailable;
		/// <summary>Image de la derniere cuisson : une seule par image.</summary>
		private static int lastSeamBakeFrame = -1;
		/// <summary>Masque alpha repris de la texture d'origine (famille
		/// cutout) : Used = false pour les overlays sans masque. Sert a
		/// detecter un changement de texture a la source (drapeau de mission
		/// choisi ou retourne apres la creation du rig).</summary>
		private readonly List<BaseMask> baseMasks = new List<BaseMask>();
		private readonly string ownerId;
		private readonly string overlayName;
		private Transform partTransform;

		// Tuile manquante de la coulure de rouille (motif Tuiles, type vol 15),
		// tiree sur le maillage : voir LosketRustSource. rustIndex = rang de
		// l'overlay qui la porte (-1 : aucun triangle tuile), position et
		// normale dans le repere objet de cet overlay, pour suivre un aileron
		// qui bouge. rustDraw se compare aux chances donnees par le reglage
		// "tuiles cassees" : la coulure apparait quand on monte le curseur.
		private bool rustResolved;
		private float rustSeed;
		private int rustIndex = -1;
		private int rustRetryFrame;
		private Vector3 rustPosObj;
		private Vector3 rustNormalObj;
		private float rustArea;
		private float rustDraw;
		private float rustLength;
		// La tuile elle-meme, calee sur la cellule de la texture : centre en
		// UV du materiau, rayon en UV et en metres (0 : pas de cellule fermee
		// autour de la source, la coulure part d'un point).
		private Vector2 rustTileUv;
		private float rustTileRadiusUv;
		private float rustTileRadius;
		/// <summary>File de rendu par defaut du shader d'overlay (Geometry+100).</summary>
		private int defaultQueue;

		/// <summary>Shader d'overlay "avant" (fondu alpha) recu a la creation. La
		/// variante differee est prise dans le bundle quand la source s'y prete
		/// (voir PickShader).</summary>
		private Shader forwardShader;

		/// <summary>Shader du materiau source de chaque overlay, tel que vu a la
		/// derniere verification : s'il change (B9PartSwitch, remplacement
		/// tardif par un autre mod), la variante d'overlay est rechoisie.</summary>
		private readonly List<Shader> sourceShaders = new List<Shader>();

		/// <summary>Reprises de l'auto-reparation par overlay. Un mod qui lit
		/// renderer.materials en boucle (BlackWindows, toutes les 1,5 s)
		/// instancie le materiau partage a chaque passage : la premiere
		/// usurpation est journalisee, les suivantes sont comptees en silence
		/// et resumees au Destroy.</summary>
		private readonly List<int> repairCounts = new List<int>();
		/// <summary>Nom du dernier materiau trouve a la place du notre.</summary>
		private string lastUsurper;
		/// <summary>Copies "(Instance)" de materiaux Losket detruites pour ne
		/// pas fuir (une par sous-maillage et par usurpation).</summary>
		private int freedCopies;

		private struct BaseMask
		{
			public bool Used;
			public Texture Texture;
			public Vector2 Scale;
			public Vector2 Offset;
		}

		public int Count { get { return overlays.Count; } }

		public IList<Renderer> Overlays { get { return overlays; } }
		public IList<Material> Materials { get { return materials; } }

		private LosketOverlayRig(string ownerId, string overlayName)
		{
			this.ownerId = ownerId;
			this.overlayName = overlayName;
		}

		/// <summary>
		/// Recense les renderers eligibles d'une piece : toute la hierarchie (et
		/// pas seulement le noeud model, ou les coiffes procedurales n'habitent
		/// pas), moins les overlays Losket, les effets lumineux, les maillages
		/// absents ou fantomes — et les renderers des pieces ENFANTS, qui sont
		/// imbriquees dans le transform du parent dans l'editeur.
		/// Les quads de drapeau (FlagDecal) sont recenses : ils sont dessines
		/// apres la coque et la masqueraient sinon.
		/// Les maillages skinnes comptent : le Panther et le Whiplash sont chacun
		/// un seul SkinnedMeshRenderer (petales de tuyere animes par des os), ne
		/// recenser que les MeshRenderer les laissait immunises.
		/// L'ordre de parcours est deterministe : la comparaison de peremption
		/// peut se faire element a element.
		/// </summary>
		public static void CollectEligible(Part part, List<Renderer> result, bool skipTiles = false)
		{
			result.Clear();
			CollectDecalNames(part, decalScratch);
			foreach (var source in part.GetComponentsInChildren<Renderer>(false)) {
				if (source == null) {
					continue;
				}
				// Tuiles de Procedural Tiled Heatshield : brulees par leur
				// propre piece, pas par celle qui les porte.
				if (skipTiles && LosketTiledShield.IsTileRenderer(source)) {
					continue;
				}
				// Seuls les maillages. Particules, lignes et trainees ne sont
				// pas des coques.
				if (!(source is MeshRenderer) && !(source is SkinnedMeshRenderer)) {
					continue;
				}
				if (IsOverlayName(source.name)) {
					continue;
				}
				// Fleches de l'overlay aerodynamique (F12) : KSP les cree a la
				// volee comme des MeshRenderer opaques parentes au transform de
				// la piece (Part.dragArrowPtr, ModuleLiftingSurface,
				// ModuleCommand). Ce sont des marqueurs d'interface, pas des
				// coques : sans ce test elles sortaient brulees et illisibles,
				// et leur longueur gonflait l'enveloppe de depot. On lit le
				// composant ArrowPointer de KSP, pas le nom de l'objet.
				if (source.GetComponent<ArrowPointer>() != null) {
					continue;
				}
				// Quad de drapeau declare par un FlagDecal de la piece : un
				// decalque translucide (file Transparent) que l'on couvre
				// quand meme, avec l'alpha du drapeau pour masque.
				var isDecal = decalScratch.Contains(source.name);
				// Effets lumineux : flares de lampes, flammes et lueurs de
				// moteurs. Rien ne se depose sur de la lumiere.
				if (IsLightEffect(source)) {
					continue;
				}
				// Maillages invisibles ou fantomes : masques de profondeur des
				// entrees de reacteur, transparents purs qui ne font pas
				// partie de la famille cutout (celle-la est couverte par le
				// masque alpha, parachutes compris), et tout materiau rendu
				// dans la file Transparent (>= 3000) : il n'ecrit pas la
				// profondeur, ce n'est pas une surface. C'est le cas des
				// panaches Waterfall (Alpha, Distortion) qui ne declarent
				// pas de tag RenderType et que seule leur file trahit.
				// Deposer sur de l'invisible fait apparaitre des formes qui
				// n'existent pas — un cylindre derriere un Goliath (issue #3).
				var sourceMaterial = source.sharedMaterial;
				if (sourceMaterial != null && sourceMaterial.shader != null) {
					var sn = sourceMaterial.shader.name;
					if (sn.IndexOf("DepthMask", StringComparison.OrdinalIgnoreCase) >= 0) {
						continue;
					}
					if (!isDecal) {
						if (!IsCutoutFamily(sn) &&
						    sourceMaterial.GetTag("RenderType", true, "Opaque") == "Transparent") {
							continue;
						}
						if (sourceMaterial.renderQueue >= TransparentQueue) {
							continue;
						}
					}
				}
				if (SourceMesh(source) == null) {
					continue;
				}
				if (source.GetComponentInParent<Part>() != part) {
					continue;
				}
				// Interieur (IVA) vu a travers les hublots. ShineFix 2 copie la
				// cabine SOUS la piece (objet "ShineFixInteriorRoot", couche 0,
				// sans InternalModel) avec un shader qui ne la dessine que dans
				// l'ouverture des hublots, et l'allume ou l'eteint selon la
				// camera. Ce n'est pas la coque : recouverte sans cette decoupe,
				// la cabine sortait de la piece en formes fantomes (tunnel
				// d'ecoutille, cone au-dessus d'un sas), et chaque bascule
				// rendait le rig perime — 5 <-> 43 overlays sur une capsule,
				// 3 <-> 271 sur le cockpit M3X Shovel, reconstruits a chaque fois.
				if (IsInterior(source)) {
					continue;
				}
				result.Add(source);
			}
		}

		/// <summary>Couche Unity de l'espace interieur de KSP (IVA).</summary>
		private const int InternalSpaceLayer = 20;

		private static readonly List<Material> materialScratch = new List<Material>();

		/// <summary>
		/// Debuts de noms des shaders qui ne dessinent un interieur qu'a
		/// travers les hublots (ShineFix 2 : InteriorClip, InteriorTransparent,
		/// WindowCrew, WindowDepth). Leur verre et leur coque (ShineFix/Glass,
		/// ShineFix/DeferredHull) restent des surfaces de la piece.
		/// </summary>
		private static readonly string[] InteriorShaderPrefixes = {
			"ShineFix/Interior",
			"ShineFix/Window",
		};

		/// <summary>
		/// Vrai si le renderer appartient a un interieur : porte par un
		/// InternalModel ou un InternalProp de KSP, rendu dans la couche de
		/// l'espace interieur, ou peint par un shader d'interieur decoupe aux
		/// hublots (copie de cabine de ShineFix, accrochee a la piece).
		/// </summary>
		private static bool IsInterior(Renderer source)
		{
			if (source.gameObject.layer == InternalSpaceLayer ||
			    source.GetComponentInParent<InternalModel>() != null ||
			    source.GetComponentInParent<InternalProp>() != null) {
				return true;
			}
			// Sans allocation : le recensement repasse a chaque test de peremption.
			source.GetSharedMaterials(materialScratch);
			for (var i = 0; i < materialScratch.Count; i++) {
				var m = materialScratch[i];
				if (m == null || m.shader == null) {
					continue;
				}
				var sn = m.shader.name;
				for (var p = 0; p < InteriorShaderPrefixes.Length; p++) {
					if (sn.StartsWith(InteriorShaderPrefixes[p], StringComparison.Ordinal)) {
						return true;
					}
				}
			}
			return false;
		}

		private static readonly List<Renderer> censusScratch = new List<Renderer>();
		private static readonly List<string> decalScratch = new List<string>();

		/// <summary>Debut de la file de rendu Transparent d'Unity.</summary>
		private const int TransparentQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

		/// <summary>
		/// Noms des quads de drapeau declares par les modules FlagDecal de la
		/// piece (textureQuadName) : c'est la declaration de KSP lui-meme, pas
		/// une devinette sur le nom du maillage.
		/// </summary>
		private static void CollectDecalNames(Part part, List<string> result)
		{
			result.Clear();
			if (part.Modules == null) {
				return;
			}
			for (var i = 0; i < part.Modules.Count; i++) {
				var decal = part.Modules[i] as FlagDecal;
				if (decal != null && !string.IsNullOrEmpty(decal.textureQuadName)) {
					result.Add(decal.textureQuadName);
				}
			}
		}

		/// <summary>Maillage porte par un renderer eligible, null sinon.</summary>
		private static Mesh SourceMesh(Renderer source)
		{
			var skinned = source as SkinnedMeshRenderer;
			if (skinned != null) {
				return skinned.sharedMesh;
			}
			var filter = source.GetComponent<MeshFilter>();
			return filter != null ? filter.sharedMesh : null;
		}

		/// <summary>
		/// Transform dont le repere est l'espace objet vu par le shader. Pour un
		/// MeshRenderer c'est le sien. Pour un SkinnedMeshRenderer, Unity
		/// skinne les sommets dans le repere de l'os racine (rootBone) quand il
		/// est renseigne, et unity_ObjectToWorld est celui de cet os.
		/// </summary>
		private static Transform ObjectRoot(Renderer r)
		{
			var skinned = r as SkinnedMeshRenderer;
			return skinned != null && skinned.rootBone != null ? skinned.rootBone : r.transform;
		}

		/// <summary>
		/// Vrai si la geometrie de la piece a change depuis la creation du rig :
		/// coiffe (re)construite, panneau largue, maillage procedural regenere.
		/// Le proprietaire recree alors le rig ; les overlays partis avec des
		/// panneaux largues ne sont pas touches (ils ne sont plus sous la piece)
		/// et emportent leur salissure.
		/// </summary>
		public bool IsStale(Part part)
		{
			CollectEligible(part, censusScratch, skipTiles);
			return IsStale(censusScratch);
		}

		/// <summary>La meme question pour un rig de tuiles (CreateForTiles) :
		/// vrai si la liste des maillages de tuiles n'est plus celle du rig.</summary>
		public bool IsStale(List<Renderer> current)
		{
			if (current.Count != sources.Count) {
				return true;
			}
			for (var i = 0; i < current.Count; i++) {
				if (!ReferenceEquals(current[i], sources[i])) {
					return true;
				}
			}
			return false;
		}

		/// <summary>
		/// Cree les overlays d'une piece. Purge d'abord tout overlay du meme nom
		/// APPARTENANT A CETTE PIECE : l'editeur clone des GameObjects vivants
		/// (symetrie, copie alt+clic) et ces orphelins resteraient pilotes par
		/// les materiaux d'une autre piece — mais les overlays des pieces
		/// enfants imbriquees et ceux partis sur des panneaux largues ne doivent
		/// pas etre detruits. La purge est limitee a son propre nom pour que les
		/// rigs de brulure et de poussiere d'une meme piece cohabitent.
		/// </summary>
		public static LosketOverlayRig Create(Part part, Shader shader, string ownerId,
			string overlayName = OverlayName)
		{
			var rig = new LosketOverlayRig(ownerId, overlayName);
			// Le rig de brulure laisse les tuiles de Procedural Tiled Heatshield
			// a leur piece, des lors qu'on sait la retrouver.
			rig.skipTiles = overlayName == OverlayName && LosketTiledShield.DecalDriven;

			var stale = 0;
			foreach (var t in part.GetComponentsInChildren<Transform>(true)) {
				if (t == null || t.name != overlayName || t.GetComponentInParent<Part>() != part) {
					continue;
				}
				// L'overlay d'un maillage de tuiles vit sous cette piece mais
				// appartient au rig de la piece "tuiles".
				if (rig.skipTiles && t.parent != null &&
				    LosketTiledShield.IsTileRenderer(t.parent.GetComponent<Renderer>())) {
					continue;
				}
				UnityEngine.Object.Destroy(t.gameObject);
				stale++;
			}

			CollectEligible(part, censusScratch, rig.skipTiles);
			rig.Build(part, shader, censusScratch, stale);
			return rig;
		}

		/// <summary>
		/// Rig de brulure d'une piece "tuiles" de Procedural Tiled Heatshield :
		/// ses overlays couvrent les maillages de tuiles qu'elle a poses, ou
		/// qu'ils soient accroches (sous elle dans l'editeur, sous les pieces
		/// couvertes en vol). La liste vient de LosketTiledShield.CollectTiles.
		/// </summary>
		public static LosketOverlayRig CreateForTiles(Part part, List<Renderer> tiles, Shader shader,
			string ownerId)
		{
			var rig = new LosketOverlayRig(ownerId, OverlayName);
			var stale = 0;
			foreach (var tile in tiles) {
				for (var i = tile.transform.childCount - 1; i >= 0; i--) {
					var child = tile.transform.GetChild(i);
					if (child.name == OverlayName) {
						UnityEngine.Object.Destroy(child.gameObject);
						stale++;
					}
				}
			}
			rig.Build(part, shader, tiles, stale);
			return rig;
		}

		private void Build(Part part, Shader shader, List<Renderer> list, int stale)
		{
			partTransform = part.transform;
			forwardShader = shader;

			foreach (var source in list) {
				var mesh = SourceMesh(source);

				var go = new GameObject(overlayName);
				go.transform.SetParent(source.transform, false);
				go.layer = source.gameObject.layer;

				// Variante avant ou differee selon le shader de la piece.
				var sourceMat = source.sharedMaterial;
				var material = new Material(PickShader(forwardShader, sourceMat));
				defaultQueue = material.renderQueue;
				if (LosketBootstrap.TemperLut != null) {
					material.SetTexture("_TemperLut", LosketBootstrap.TemperLut);
				}

				// Pieces a texture ajouree (parachutes, poutrelles, grilles) : on
				// reprend l'alpha de la texture d'origine comme masque de
				// decoupe, mais UNIQUEMENT si le shader de base est de type
				// cutout/transparent. Sur les shaders opaques de KSP, l'alpha de
				// _MainTex encode la specularite : le prendre pour un masque
				// effacerait le depot sur les zones mates.
				var mask = new BaseMask();
				if (sourceMat != null && sourceMat.shader != null && MainTextureOf(sourceMat) != null &&
				    IsCutoutFamily(sourceMat.shader.name)) {
					mask.Used = true;
					RefreshBaseMask(material, sourceMat, ref mask);
					material.SetFloat("_UseBaseAlpha", 1f);
				}

				Renderer renderer;
				Bounds bounds;
				MeshFilter filter = null;
				var skinnedSource = source as SkinnedMeshRenderer;
				if (skinnedSource != null) {
					// Maillage skinne : l'overlay est lui aussi un
					// SkinnedMeshRenderer, sur le meme maillage (poids et
					// bindposes compris) et les memes os. Unity le deforme a
					// l'identique : la tuyere animee reste couverte.
					var skinned = go.AddComponent<SkinnedMeshRenderer>();
					skinned.sharedMesh = mesh;
					skinned.bones = skinnedSource.bones;
					skinned.rootBone = skinnedSource.rootBone;
					skinned.quality = skinnedSource.quality;
					skinned.updateWhenOffscreen = skinnedSource.updateWhenOffscreen;
					skinned.localBounds = skinnedSource.localBounds;
					renderer = skinned;
					bounds = skinnedSource.localBounds;
				} else {
					filter = go.AddComponent<MeshFilter>();
					filter.sharedMesh = mesh;
					renderer = go.AddComponent<MeshRenderer>();
					bounds = mesh.bounds;
				}
				// Un materiau par sous-maillage, sinon seuls les premiers sont couverts.
				var slots = new Material[mesh.subMeshCount];
				for (var i = 0; i < slots.Length; i++) {
					slots[i] = material;
				}
				renderer.sharedMaterials = slots;
				renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				renderer.receiveShadows = false;

				overlays.Add(renderer);
				sources.Add(source);
				sourceShaders.Add(sourceMat != null ? sourceMat.shader : null);
				materials.Add(material);
				materialSlots.Add(slots);
				repairCounts.Add(0);
				meshBounds.Add(bounds);
				baseMasks.Add(mask);
				var isTile = filter != null && LosketTiledShield.IsTileRenderer(source);
				tileSources.Add(isTile);
				filters.Add(filter);
			}

			FollowSortOrder(part);

			LosketBootstrap.Log(ownerId + " : " + overlays.Count + " overlay(s)" +
				(stale > 0 ? ", " + stale + " orphelin(s) purge(s)" : ""));
		}

		/// <summary>Pousse les parametres vers tous les overlays de la piece.</summary>
		public void Apply(BurnParams p)
		{
			var rustPos = Vector4.zero;
			var rustNormal = new Vector4(0f, 1f, 0f, 1f);
			var rustTile = Vector4.zero;
			if (p.Pattern > 1.5f && p.TileStyle > 0.5f && p.TileBroken > 0f) {
				RustVectors(p, ref rustPos, ref rustNormal, ref rustTile);
			}

			for (var i = 0; i < materials.Count; i++) {
				var r = overlays[i];
				if (r == null) {
					continue;
				}
				var m = materials[i];

				// Suit la visibilite du renderer d'origine : une voile de
				// parachute repliee (renderer desactive) ne doit pas laisser un
				// fantome de poussiere flotter a sa place.
				var src = sources[i];
				var srcVisible = src != null && src.enabled;
				var tile = tileSources[i];
				if (r.enabled != srcVisible) {
					r.enabled = srcVisible;
				}
				if (!srcVisible) {
					continue;
				}
				var srcMat = src.sharedMaterial;

				// Le shader de base a change (B9PartSwitch, remplacement tardif
				// par un autre mod) : la variante d'overlay est rechoisie. Les
				// proprietes du materiau survivent au changement de shader.
				var srcShader = srcMat != null ? srcMat.shader : null;
				if (!ReferenceEquals(srcShader, sourceShaders[i])) {
					sourceShaders[i] = srcShader;
					var want = PickShader(forwardShader, srcMat);
					if (!ReferenceEquals(m.shader, want)) {
						m.shader = want;
					}
				}

				// Le masque alpha suit la texture d'origine : FlagDecal change
				// le drapeau (choix de mission, miroir) apres la creation du
				// rig, et le rig n'est pas perime pour autant (memes renderers).
				var mask = baseMasks[i];
				if (mask.Used && srcMat != null && srcMat.HasProperty(MainTexId) &&
				    (!ReferenceEquals(srcMat.mainTexture, mask.Texture) ||
				     srcMat.mainTextureScale != mask.Scale ||
				     srcMat.mainTextureOffset != mask.Offset)) {
					RefreshBaseMask(m, srcMat, ref mask);
					baseMasks[i] = mask;
				}

				// Auto-reparation : d'autres systemes de KSP (variantes,
				// highlighter, opacite de l'editeur) reassignent parfois les
				// materiaux des renderers qu'ils trouvent sous le modele, et
				// un simple acces a renderer.materials par un autre mod
				// remplace chaque slot par une copie "(Instance)". On
				// journalise l'usurpateur - piece a conviction - une seule
				// fois par overlay, on reprend la main sur tous les
				// sous-maillages et on detruit les copies de notre materiau
				// pour ne pas les laisser fuir.
				var current = r.sharedMaterial;
				if (!ReferenceEquals(current, m)) {
					Repair(i, r, m, current);
				}

				// Le mod refait son maillage de tuiles sur place, nombre de
				// sous-maillages compris.
				if (tile) {
					SyncSlots(i, r, m, src);
				}

				var b = meshBounds[i];

				// Tout le motif (bruit, gradient, carte des stries) est calcule
				// dans l'espace "motif" : le repere du vaisseau capture au
				// premier vol de la piece (p.PartToPattern, identite dans
				// l'editeur). C'est ce qui rend le motif continu entre pieces
				// voisines, fige quel que soit le vol, et sans surprise au
				// docking : chaque vaisseau conserve le repere qu'il a capture,
				// la seule couture est au port d'amarrage.
				var objToPart = partTransform.worldToLocalMatrix * ObjectRoot(r).localToWorldMatrix;
				var objToPattern = p.PartToPattern * objToPart;
				var dirPattern = p.PartToPattern.MultiplyVector(
					partTransform.InverseTransformDirection(p.WorldFlowDir)).normalized;

				// Fenetre du gradient positionnel : celle du vaisseau entier si
				// le module l'a figee (continuite aux joints), sinon l'AABB du
				// maillage projete sur l'axe du flux, en espace motif.
				float flowMin, flowRange;
				if (p.UsePatternWindow) {
					flowMin = p.PatternWindowMin;
					flowRange = p.PatternWindowRange;
				} else {
					var centerP = objToPattern.MultiplyPoint3x4(b.center);
					var extentP =
						Mathf.Abs(Vector3.Dot(dirPattern, objToPattern.MultiplyVector(new Vector3(b.extents.x, 0f, 0f)))) +
						Mathf.Abs(Vector3.Dot(dirPattern, objToPattern.MultiplyVector(new Vector3(0f, b.extents.y, 0f)))) +
						Mathf.Abs(Vector3.Dot(dirPattern, objToPattern.MultiplyVector(new Vector3(0f, 0f, b.extents.z))));
					flowMin = Vector3.Dot(centerP, dirPattern) - extentP;
					flowRange = 2f * extentP;
				}

				// Axe de la colonne vertebrale : la plus grande dimension du
				// maillage, portee en espace motif et debarrassee de sa
				// composante le long du flux. C'est la ligne de stagnation d'un
				// corps allonge frappe de biais ; la composante axiale du flux
				// donne la derive des stries vers l'aval. Si le flux est
				// parallele a l'axe de coque, on prend une perpendiculaire
				// quelconque, stable.
				var hullAxis = objToPattern.MultiplyVector(LongestAxis(b.size)).normalized;
				var axial = Vector3.Dot(dirPattern, hullAxis);
				var spine = hullAxis - dirPattern * axial;
				float slant;
				if (spine.sqrMagnitude < 1e-4f) {
					spine = Mathf.Abs(dirPattern.y) < 0.9f
						? Vector3.Cross(dirPattern, Vector3.up)
						: Vector3.Cross(dirPattern, Vector3.right);
					slant = 0f;
				} else {
					slant = axial * 0.5f;
				}
				spine.Normalize();

				m.SetMatrix("_ObjToPattern", objToPattern);
				m.SetMatrix("_ObjToPart", objToPart);
				m.SetVector("_EnvMin", new Vector4(p.EnvelopeMin.x, p.EnvelopeMin.y,
					p.EnvelopeMin.z, p.UseEnvelope ? 1f : 0f));
				m.SetVector("_EnvMax", p.EnvelopeMax);
				m.SetVector("_BurnDirW", p.WorldFlowDir);
				m.SetVector("_BurnDirO", dirPattern);
				m.SetVector("_SpineAxisO", spine);
				m.SetFloat("_SlantAft", slant);
				m.SetFloat("_FlowMin", flowMin);
				m.SetFloat("_FlowRange", flowRange);
				m.SetFloat("_BurnMag", p.BurnMag);
				// Tuiles en relief sous le motif Tuiles : de la ceramique, pas de
				// l'acier, donc pas de revenu. Le shader ne le coupe qu'aux deux
				// tiers sur des tuiles (1 - densite de joints, soit 1 - 0,32) :
				// une piece dont le pic de temperature tombait dans les jaunes de
				// la LUT (470 a 530 K) sortait doree d'un bord a l'autre, ses
				// voisines plus chaudes voilees de gris, les plus froides noires
				// (retour du joueur du 2026-11-28). La temperature est remise a
				// zero elle aussi : c'est elle qui teinte les coulures pales, qui
				// fondent vers la couleur du revenu et non vers celle du depot.
				var ceramic = tile && p.Pattern > 1.5f;
				m.SetFloat("_PeakTemp", ceramic ? 0f : p.PeakTemp);
				m.SetFloat("_TemperGain", ceramic ? 0f : p.TemperGain);
				m.SetFloat("_DirPower", p.DirPower);
				m.SetFloat("_Spread", p.Spread);
				m.SetFloat("_Wrap", p.Wrap);
				m.SetFloat("_RingMask", p.RingMask);
				m.SetFloat("_Sharpness", p.Sharpness);
				m.SetFloat("_Streak", p.Streak);
				m.SetFloat("_NoiseScale", p.NoiseScale);
				m.SetFloat("_Pattern", p.Pattern);
				m.SetFloat("_Bleach", p.Bleach);
				m.SetColor("_SootColor", p.DepositColor);
				m.SetFloat("_SootGain", p.SootGain);
				m.SetFloat("_SpotCut", p.SpotCut);
				m.SetFloat("_NoiseWarp", p.NoiseWarp);
				m.SetFloat("_Matte", p.Matte);

				// Motif Tuiles : carte de joints de la texture de base, cuite une
				// fois par texture (SeamMapFor), seulement quand le motif est en
				// service : la cuisson coute un blit, inutile pour la suie.
				LosketTileChart chart = null;
				if (p.Pattern > 1.5f && tile) {
					// Tuiles en vraie geometrie : ni joints peints ni UV continus.
					// La carte des tuiles fournit les deux (LosketTileChart) ;
					// tant qu'elle n'est pas prete, le motif ne dessine rien.
					chart = LosketTileChart.For(SourceMesh(src),
						ObjectRoot(r).InverseTransformDirection(p.WorldFlowDir));
					m.SetTexture("_SeamMap", chart != null ? chart.Seam : null);
					m.SetFloat("_SeamOn", chart != null ? 1f : 0f);
					m.SetTexture("_TileBase", chart != null ? chart.Base : null);
					// La texture de base de la carte fait le double de sa carte
					// de joints, comme une texture de piece.
					m.SetFloat("_TileBaseLod", 1f);
					m.SetTextureScale("_BaseTex", Vector2.one);
					m.SetTextureOffset("_BaseTex", Vector2.zero);
				} else if (p.Pattern > 1.5f) {
					var baseTexture = MainTextureOf(srcMat);
					var seam = SeamMapFor(baseTexture);
					m.SetTexture("_SeamMap", seam);
					m.SetFloat("_SeamOn", seam != null ? 1f : 0f);
					// Le lisere de pres se lit dans la texture elle-meme, au
					// niveau de mip dont le texel vaut celui de la carte.
					m.SetTexture("_TileBase", baseTexture);
					m.SetFloat("_TileBaseLod", seam != null ? BaseLodOf(baseTexture, seam) : 1f);
					// La marche se fait dans les UV de la texture de base telle
					// que la piece l'affiche : echelle et decalage du materiau
					// compris. Le masque alpha les copie deja pour la famille
					// cutout ; ici pour les autres, sinon une texture repetee
					// par le materiau donnerait des joints decales de ceux
					// qu'on voit.
					if (!mask.Used && baseTexture != null) {
						m.SetTextureScale("_BaseTex", srcMat.mainTextureScale);
						m.SetTextureOffset("_BaseTex", srcMat.mainTextureOffset);
					}
				} else {
					m.SetFloat("_SeamOn", 0f);
					m.SetTexture("_TileBase", null);
				}
				if (tile) {
					// L'overlay porte la carte quand le motif Tuiles la demande,
					// le maillage du mod (UV d'atlas) sinon.
					var wanted = chart != null ? chart.Mesh : SourceMesh(src);
					if (!ReferenceEquals(filters[i].sharedMesh, wanted)) {
						filters[i].sharedMesh = wanted;
					}
				}
				// Cellules de tirage du motif : comptees en texels de la carte.
				// Sur des tuiles en relief elles se donnent en metres, et les
				// coulures sont allongees (LosketTileChart.TileSizeFor).
				var objScale = ObjectRoot(r).lossyScale;
				m.SetFloat("_TileSize", chart != null
					? chart.TileSizeFor(p.TileSize, Mathf.Max(Mathf.Abs(objScale.x),
						Mathf.Max(Mathf.Abs(objScale.y), Mathf.Abs(objScale.z))))
					: p.TileSize);
				m.SetFloat("_LeakFrac", p.TileLeak);
				m.SetFloat("_BrokenFrac", p.TileBroken);
				m.SetFloat("_StreakLength", p.TileLength * (chart != null ? LosketTileChart.StreakScale : 1f));
				m.SetFloat("_FanTan", Mathf.Tan(p.TileFan * Mathf.Deg2Rad));
				m.SetFloat("_EdgeWear", p.TileEdgeWear);
				m.SetFloat("_TileStyle", p.TileStyle > 0.5f ? 1f : 0f);
				m.SetFloat("_TileSeed", p.TileSeed);
				// Pas de tuile manquante peinte sur des tuiles en relief : le
				// mod en retire de vraies (perte de tuiles a la rentree).
				m.SetVector("_RustPos", tile ? Vector4.zero : rustPos);
				m.SetVector("_RustNormal", rustNormal);
				// Le rayon en UV n'est donne qu'a l'overlay qui porte la
				// tuile : lui seul la dessine, les autres n'en gardent que
				// la largeur de depart de la coulure.
				m.SetVector("_RustTile", i == rustIndex && !tile
					? rustTile : new Vector4(0f, 0f, 0f, rustTile.w));

				// Le point d'impact est stocke en espace piece ; le shader
				// travaille en espace motif, comme pour le bruit.
				var spot = p.PartToPattern.MultiplyPoint3x4(p.SpotPosPart);
				m.SetVector("_SpotPos",
					new Vector4(spot.x, spot.y, spot.z, p.SpotEnabled ? 1f : 0f));
				var jet = p.PartToPattern.MultiplyVector(p.SpotFlowPart);
				m.SetVector("_SpotAxis", jet.sqrMagnitude > 1e-8f ? jet.normalized : -dirPattern);
				m.SetFloat("_SpotRadius", p.SpotRadius);
				m.SetFloat("_SpotStretch", p.SpotStretch);

				// File de rendu : celle demandee (brulure Geometry+100, poussiere
				// juste apres), mais toujours DERRIERE la surface couverte. Un
				// decalque de drapeau (AlphaTest+50 ou Transparent) est dessine
				// apres la coque : un overlay laisse a Geometry+100 serait
				// recouvert par le drapeau propre. Le rang brulure/poussiere
				// est conserve au-dela de la source.
				var baseQueue = p.RenderQueue > 0 ? p.RenderQueue : defaultQueue;
				var rank = baseQueue - defaultQueue;
				var srcQueue = srcMat != null ? srcMat.renderQueue : 0;
				var queue = Math.Max(baseQueue, srcQueue + 1 + rank);
				if (m.renderQueue != queue) {
					m.renderQueue = queue;
				}
			}
		}

		/// <summary>
		/// Garde un materiau par sous-maillage sur l'overlay d'un maillage de
		/// tuiles : le mod reconstruit ce maillage sur place (reglage change
		/// dans l'editeur, tuiles perdues en vol) et leur nombre change avec
		/// lui. Sans cela les sous-maillages en plus resteraient nus.
		/// </summary>
		private void SyncSlots(int i, Renderer r, Material m, Renderer source)
		{
			var mesh = SourceMesh(source);
			var count = mesh != null ? mesh.subMeshCount : 0;
			if (count == 0 || count == materialSlots[i].Length) {
				return;
			}
			var slots = new Material[count];
			for (var k = 0; k < count; k++) {
				slots[k] = m;
			}
			materialSlots[i] = slots;
			r.sharedMaterials = slots;
		}

		private bool SourceVisible(int i)
		{
			var s = sources[i];
			return s != null && s.enabled && s.gameObject.activeInHierarchy;
		}

		/// <summary>
		/// Position (espace motif, w = 1) et normale (w = longueur en metres)
		/// de la tuile manquante, pour le shader. Laisse les vecteurs tels
		/// quels (w = 0 : pas de coulure) tant que les cartes de joints ne
		/// sont pas cuites, si la piece n'a pas de tuiles, ou si le tirage ne
		/// lui donne pas de tuile manquante.
		/// </summary>
		private void RustVectors(BurnParams p, ref Vector4 pos, ref Vector4 normal, ref Vector4 tile)
		{
			// A refaire si la graine a change (nouveau lancement, nettoyage),
			// si le maillage elu n'est plus affiche (variante B9PartSwitch),
			// et de temps en temps tant qu'aucune tuile n'a ete trouvee (des
			// renderers peuvent s'allumer apres le premier passage).
			if (rustResolved) {
				if (rustSeed != p.TileSeed ||
				    (rustIndex >= 0 && (overlays[rustIndex] == null || !SourceVisible(rustIndex))) ||
				    (rustIndex < 0 && Time.frameCount - rustRetryFrame > 300)) {
					rustResolved = false;
				}
			}
			if (!rustResolved && !ResolveRust(p.TileSeed)) {
				return;
			}
			if (rustIndex < 0 || rustDraw >= LosketRustSource.Chance(p.TileBroken, rustArea)) {
				return;
			}
			var toPattern = p.PartToPattern * partTransform.worldToLocalMatrix *
				ObjectRoot(overlays[rustIndex]).localToWorldMatrix;
			var q = toPattern.MultiplyPoint3x4(rustPosObj);
			var n = toPattern.MultiplyVector(rustNormalObj).normalized;
			pos = new Vector4(q.x, q.y, q.z, 1f);
			normal = new Vector4(n.x, n.y, n.z, rustLength);
			tile = new Vector4(rustTileUv.x, rustTileUv.y, rustTileRadiusUv, rustTileRadius);
		}

		/// <summary>
		/// Tire la tuile manquante sur les maillages tuiles affiches de la
		/// piece. Faux tant qu'une carte de joints reste a cuire (une par
		/// image) : on reviendra a l'image suivante. Les maillages skinnes
		/// sont ignores (leurs sommets ne sont pas dans le repere de l'objet),
		/// comme ceux que Unity ne laisse pas lire.
		/// </summary>
		private bool ResolveRust(float seed)
		{
			var sampler = new LosketRustSource.Sampler(seed);
			RenderTexture pickedSeam = null;
			for (var i = 0; i < overlays.Count; i++) {
				var r = overlays[i];
				if (r == null || !SourceVisible(i) || sources[i] is SkinnedMeshRenderer ||
				    tileSources[i]) {
					continue;
				}
				var srcMat = sources[i].sharedMaterial;
				var baseTexture = MainTextureOf(srcMat);
				if (baseTexture == null) {
					continue;
				}
				var seam = SeamMapFor(baseTexture);
				if (seam == null) {
					if (seamMapUnavailable) {
						break;
					}
					return false;
				}
				byte[] grid;
				if (!seamGrids.TryGetValue(baseTexture, out grid) || !LosketRustSource.AnyTiled(grid)) {
					continue;
				}
				var mesh = SourceMesh(sources[i]);
				if (mesh == null || !mesh.isReadable) {
					continue;
				}
				var toPart = partTransform.worldToLocalMatrix * ObjectRoot(r).localToWorldMatrix;
				sampler.AddMesh(i, mesh.vertices, mesh.normals, mesh.uv, mesh.triangles, toPart, grid,
					srcMat.mainTextureScale, srcMat.mainTextureOffset);
				if (sampler.Result.Found && sampler.Result.Mesh == i) {
					pickedSeam = seam;
				}
			}
			var pick = sampler.Result;
			rustResolved = true;
			rustSeed = seed;
			rustRetryFrame = Time.frameCount;
			rustIndex = pick.Found ? pick.Mesh : -1;
			rustPosObj = pick.Position;
			rustNormalObj = pick.Normal;
			rustArea = sampler.Area;
			rustDraw = sampler.Next();
			// Longueur : de 35 a 60 % du cote d'un carre de meme surface que
			// les tuiles de la piece (3 a 5 m sur le nez du Starship SEP).
			rustLength = Mathf.Max(0.5f, Mathf.Sqrt(rustArea) * (0.35f + 0.25f * sampler.Next()));

			// Calage sur la tuile de la texture : la carte de joints est
			// relue texel pour texel autour de la source, la cellule fermee
			// qui la contient donne le centre et le rayon de la tuile, et la
			// source est ramenee a ce centre.
			rustTileUv = pick.Uv;
			rustTileRadiusUv = 0f;
			rustTileRadius = 0f;
			if (pick.Found && pickedSeam != null && pick.MetresPerUv > 0f) {
				var window = LosketRustSource.ReadWindow(pickedSeam, pick.Uv);
				var x = pick.Uv.x * window.MapWidth - window.X0;
				var y = pick.Uv.y * window.MapHeight - window.Y0;
				float radius;
				if (LosketRustSource.FindTile(window.Data, ref x, ref y, out radius)) {
					rustTileUv = new Vector2((window.X0 + x) / window.MapWidth,
						(window.Y0 + y) / window.MapHeight);
					rustTileRadiusUv = radius / window.MapWidth;
					rustTileRadius = rustTileRadiusUv * pick.MetresPerUv;
					rustPosObj = LosketRustSource.UvToObject(pick, rustTileUv);
				}
			}
			if (pick.Found) {
				LosketBootstrap.Log(ownerId + " : tuile manquante tiree sur '" + sources[rustIndex].name +
					"' (" + rustArea.ToString("F0") + " m2 de tuiles, coulure de " +
					rustLength.ToString("F1") + " m, tirage " + rustDraw.ToString("F2") +
					(rustTileRadius > 0f
						? ", tuile de " + (200f * rustTileRadius).ToString("F0") + " cm"
						: ", pas de tuile fermee autour") + ")");
			}
			return true;
		}

		private static readonly int MainTexId = Shader.PropertyToID("_MainTex");

		/// <summary>Texture de base d'un materiau, null s'il n'a pas de
		/// propriete _MainTex. Material.mainTexture journalise une erreur a
		/// chaque appel dans ce cas ; le motif Tuiles la demande a chaque
		/// image.</summary>
		private static Texture MainTextureOf(Material material)
		{
			return material != null && material.HasProperty(MainTexId)
				? material.mainTexture : null;
		}

		/// <summary>Copie texture, echelle et decalage de la source vers le
		/// masque alpha de l'overlay, et memorise ce qui a ete copie.</summary>
		private static void RefreshBaseMask(Material overlay, Material sourceMat, ref BaseMask mask)
		{
			mask.Texture = sourceMat.mainTexture;
			mask.Scale = sourceMat.mainTextureScale;
			mask.Offset = sourceMat.mainTextureOffset;
			overlay.SetTexture("_BaseTex", mask.Texture);
			overlay.SetTextureScale("_BaseTex", mask.Scale);
			overlay.SetTextureOffset("_BaseTex", mask.Offset);
		}

		/// <summary>Reprend la main sur l'overlay i dont le premier slot
		/// n'est plus notre materiau : reassigne tous les sous-maillages
		/// (MeshRenderer comme SkinnedMeshRenderer, via sharedMaterials) puis
		/// detruit les copies "(Instance)" de notre materiau qui y etaient.</summary>
		private void Repair(int i, Renderer r, Material m, Material current)
		{
			var count = repairCounts[i] + 1;
			repairCounts[i] = count;
			lastUsurper = current != null ? current.name : "null";
			if (count == 1) {
				LosketBootstrap.LogWarning(ownerId + " : materiau de l'overlay " + i +
					" remplace par '" +
					(current != null ? current.name + "' (shader " +
						(current.shader != null ? current.shader.name : "null") + ")" : "null'") +
					" - reassigne (les reprises suivantes sont comptees en silence)");
			}
			// Les anciens slots sont lus AVANT la reassignation : une fois
			// retires du renderer, plus rien ne les reference et les copies
			// peuvent etre detruites sans priver personne.
			var usurped = r.sharedMaterials;
			r.sharedMaterials = materialSlots[i];
			ReleaseCopies(usurped, m);
		}

		/// <summary>Detruit, parmi des materiaux retires d'un renderer, ceux
		/// qui sont des copies "(Instance)" d'un materiau Losket. Tout autre
		/// materiau peut appartenir a un autre mod : on n'y touche pas.</summary>
		private void ReleaseCopies(Material[] usurped, Material own)
		{
			if (usurped == null) {
				return;
			}
			for (var k = 0; k < usurped.Length; k++) {
				var u = usurped[k];
				if (!IsLosketCopy(u, own)) {
					continue;
				}
				UnityEngine.Object.Destroy(u);
				freedCopies++;
			}
		}

		/// <summary>Vrai si u est une copie instanciee par Unity de notre
		/// materiau own : meme shader et nom en "... (Instance)". Les
		/// materiaux originaux du rig ne sont jamais des copies.</summary>
		private bool IsLosketCopy(Material u, Material own)
		{
			if (u == null || ReferenceEquals(u, own) || materials.Contains(u)) {
				return false;
			}
			if (!ReferenceEquals(u.shader, own.shader)) {
				return false;
			}
			return u.name != null && u.name.EndsWith(" (Instance)", StringComparison.Ordinal);
		}

		// --- Ordre de tri : l'overlay suit sa source -------------------------

		/// <summary>
		/// Rigs dont les overlays recopient l'ordre de tri de leur source
		/// (Renderer.sortingOrder) avant chaque rendu : ceux des pieces
		/// habitees, en vol.
		///
		/// Pour percer une vitre, Real Windows pose a chaque image un cache
		/// qui ecrit la profondeur des vitres, puis fait dessiner la coque de
		/// la piece juste apres lui en lui donnant un ordre de tri de 1000 et
		/// plus. Chez Unity cet ordre prime sur la file de rendu : un overlay
		/// reste a 0 passerait AVANT la coque et serait recouvert par elle -
		/// plus aucune marque sur un cockpit. Tant que Real Windows prenait
		/// nos overlays pour de la coque il les reordonnait lui-meme ; depuis
		/// qu'il les laisse de cote (voir ForwardShaderName), c'est a nous de
		/// suivre. La regle ne dit rien de Real Windows : un overlay se trie
		/// avec la surface qu'il couvre, quel que soit le mod qui la deplace.
		/// Limitee aux pieces a interieur pour ne pas interroger a chaque
		/// camera les milliers d'overlays d'un gros vaisseau : ce sont les
		/// seules dont la coque est percee.
		/// </summary>
		private static readonly List<LosketOverlayRig> sortFollowers =
			new List<LosketOverlayRig>();
		private static readonly Camera.CameraCallback sortPreCull = OnSortPreCull;
		private static readonly Camera.CameraCallback sortPreRender = OnSortPreRender;

		private static bool HasInterior(Part part)
		{
			var info = part.partInfo;
			return info != null && info.internalConfig != null &&
			       info.internalConfig.HasValue("name");
		}

		private void FollowSortOrder(Part part)
		{
			if (!HighLogic.LoadedSceneIsFlight || overlays.Count == 0 || !HasInterior(part)) {
				return;
			}
			if (sortFollowers.Count == 0) {
				Camera.onPreCull += sortPreCull;
				Camera.onPreRender += sortPreRender;
			}
			sortFollowers.Add(this);
		}

		private void UnfollowSortOrder()
		{
			if (sortFollowers.Remove(this) && sortFollowers.Count == 0) {
				Camera.onPreCull -= sortPreCull;
				Camera.onPreRender -= sortPreRender;
			}
		}

		/// <summary>Recopie l'ordre de tri des sources. Vrai si un overlay a
		/// du etre deplace. Les rigs abandonnes sans Destroy (remplaces apres
		/// un recensement perime) sortent de la liste quand leur dernier
		/// overlay a disparu ; ceux partis sur un panneau largue continuent de
		/// suivre leur panneau.</summary>
		private static bool SyncSortOrders()
		{
			var moved = false;
			for (var i = sortFollowers.Count - 1; i >= 0; i--) {
				var rig = sortFollowers[i];
				var alive = false;
				for (var k = 0; k < rig.overlays.Count; k++) {
					var overlay = rig.overlays[k];
					var source = rig.sources[k];
					if (overlay == null || source == null) {
						continue;
					}
					alive = true;
					var order = source.sortingOrder;
					if (overlay.sortingOrder != order) {
						overlay.sortingOrder = order;
						moved = true;
					}
				}
				if (!alive) {
					rig.UnfollowSortOrder();
				}
			}
			return moved;
		}

		private static void OnSortPreCull(Camera camera)
		{
			SyncSortOrders();
		}

		/// <summary>Un ordre qui a encore bouge entre notre onPreCull et le
		/// rendu a ete change par un abonne passe apres nous (Real Windows s'y
		/// abonne a l'entree en vol, parfois apres le premier rig) : on se
		/// remet en fin de liste pour lire, des l'image suivante, les ordres
		/// definitifs. Une seule image decalee, puis plus rien.</summary>
		private static void OnSortPreRender(Camera camera)
		{
			if (SyncSortOrders() && sortFollowers.Count > 0) {
				Camera.onPreCull -= sortPreCull;
				Camera.onPreCull += sortPreCull;
			}
		}

		public void Destroy()
		{
			UnfollowSortOrder();
			var repairs = 0;
			foreach (var count in repairCounts) {
				repairs += count;
			}
			for (var i = 0; i < overlays.Count; i++) {
				var overlay = overlays[i];
				if (overlay == null) {
					continue;
				}
				// Des copies peuvent encore etre en place si l'usurpation
				// a eu lieu apres le dernier Apply : on les retire avant de
				// detruire l'objet, sinon elles survivent au renderer.
				if (i < materials.Count && materials[i] != null &&
				    !ReferenceEquals(overlay.sharedMaterial, materials[i])) {
					var usurped = overlay.sharedMaterials;
					overlay.sharedMaterials = materialSlots[i];
					ReleaseCopies(usurped, materials[i]);
				}
				UnityEngine.Object.Destroy(overlay.gameObject);
			}
			foreach (var material in materials) {
				if (material != null) {
					UnityEngine.Object.Destroy(material);
				}
			}
			if (repairs > 0) {
				LosketBootstrap.Log(ownerId + " : " + repairs + " reprise(s) de materiau sur " +
					overlays.Count + " overlay(s), " + freedCopies +
					" copie(s) liberee(s), derniere copie : '" + lastUsurper + "'");
			}
			overlays.Clear();
			materials.Clear();
			materialSlots.Clear();
			repairCounts.Clear();
			meshBounds.Clear();
			baseMasks.Clear();
			sourceShaders.Clear();
			tileSources.Clear();
			filters.Clear();
		}

		private static Shader deferredShader;
		private static bool deferredLookedUp;

		/// <summary>
		/// Choisit la variante d'overlay d'apres le shader de BASE. Sur une
		/// camera en rendu differe (mod Deferred), Unity ne rend dans le
		/// G-buffer que les objets dont le shader a une passe "Deferred" ; les
		/// autres (TexturesUnlimited 1.5, Shaddy, vieux decals...) sont dessines
		/// en avant, APRES l'eclairage differe. Un decal G-buffer pose sur une
		/// telle piece serait recouvert par elle - c'etait le Mk3 TURD sans
		/// aucune marque : il lui faut l'overlay avant, fondu par-dessus.
		/// Unity 2019 n'expose pas les tags des passes au runtime, on se fie a
		/// leur NOM : "DEFERRED" est celui que generent les surface shaders et
		/// le Standard - donc les shaders de remplacement de Deferred et ceux de
		/// TU 1.6. Dans le doute, l'overlay avant : il marche partout, il laisse
		/// seulement filtrer les reflets. Sans Deferred, les deux variantes se
		/// rendent a l'identique.
		/// </summary>
		private static Shader PickShader(Shader forward, Material sourceMat)
		{
			if (!deferredLookedUp) {
				deferredLookedUp = true;
				deferredShader = FindShader(DeferredShaderName);
			}
			if (deferredShader == null || !RendersDeferred(sourceMat)) {
				return forward;
			}
			return deferredShader;
		}

		/// <summary>Vrai si le materiau a une passe nommee DEFERRED, donc si
		/// une camera en rendu differe le dessine dans le G-buffer.</summary>
		public static bool RendersDeferred(Material m)
		{
			return m != null && m.shader != null && m.FindPass("DEFERRED") >= 0;
		}

		/// <summary>Famille de shaders a decoupe/transparence dont l'alpha de la
		/// texture sert de masque de depot (parachutes, ailes, poutrelles).</summary>
		private static bool IsCutoutFamily(string shaderName)
		{
			return shaderName.IndexOf("Cutoff", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Translucent", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Alpha", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static bool IsLightEffect(Renderer source)
		{
			var name = source.name;
			if (name.IndexOf("flare", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    name.IndexOf("flame", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    name.IndexOf("plume", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    name.IndexOf("glow", StringComparison.OrdinalIgnoreCase) >= 0) {
				return true;
			}

			var material = source.sharedMaterial;
			if (material == null || material.shader == null) {
				return false;
			}
			var shaderName = material.shader.name;
			return shaderName.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0 ||
			       shaderName.IndexOf("Distortion", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		/// <summary>Marge ajoutee a la boite mesuree (m) : une surface posee
		/// exactement sur une face de la boite ne doit pas scintiller.</summary>
		private const float BoundsMargin = 0.03f;

		/// <summary>
		/// Boite englobant, en espace piece, la geometrie VISIBLE de la piece a
		/// cet instant : les memes renderers que ceux que couvrent les
		/// overlays, moins ceux qui sont eteints (voile de parachute dans son
		/// sac). Faux si la piece n'a rien de visible.
		/// Pour un maillage skinne, la boite est celle declaree par le modele
		/// (localBounds), qui couvre en general toute l'amplitude de
		/// l'animation : un deployable skinne n'est donc pas decoupe.
		/// </summary>
		public static bool MeasurePartBounds(Part part, out Vector3 min, out Vector3 max)
		{
			min = Vector3.zero;
			max = Vector3.zero;
			CollectEligible(part, censusScratch);
			var toPart = part.transform.worldToLocalMatrix;
			var any = false;
			for (var i = 0; i < censusScratch.Count; i++) {
				var r = censusScratch[i];
				if (!r.enabled) {
					continue;
				}
				var skinned = r as SkinnedMeshRenderer;
				var b = skinned != null ? skinned.localBounds : SourceMesh(r).bounds;
				var objToPart = toPart * ObjectRoot(r).localToWorldMatrix;
				for (var corner = 0; corner < 8; corner++) {
					var p = objToPart.MultiplyPoint3x4(b.center + new Vector3(
						(corner & 1) == 0 ? -b.extents.x : b.extents.x,
						(corner & 2) == 0 ? -b.extents.y : b.extents.y,
						(corner & 4) == 0 ? -b.extents.z : b.extents.z));
					if (!any) {
						min = p;
						max = p;
						any = true;
					} else {
						min = Vector3.Min(min, p);
						max = Vector3.Max(max, p);
					}
				}
			}
			if (any) {
				min -= Vector3.one * BoundsMargin;
				max += Vector3.one * BoundsMargin;
			}
			return any;
		}

		/// <summary>
		/// Carte de joints d'une texture de base, cuite a la premiere demande
		/// par Losket/SeamMap, en trois Graphics.Blit : une pre-passe
		/// log-luminance (moyenne et minimum des quatre texels sous chaque
		/// texel de la carte), le detecteur de lignes, puis un lissage, les
		/// deux premiers dans des cibles provisoires et le dernier dans une
		/// RenderTexture a demi-resolution, deux canaux de 8 bits si possible
		/// (le joint, et le joint s'il est peint en sombre),
		/// avec mipmaps (le shader d'overlay lit le niveau dont le texel vaut
		/// son pas de marche) et le mode de repetition de la texture d'origine.
		/// Null sans texture, sans shader, ou si une autre carte a deja ete
		/// cuite dans cette image (le motif ne dessine alors rien, et la
		/// demande revient a l'image suivante).
		/// </summary>
		/// <summary>Niveau de mip de la texture de base, compte depuis le
		/// premier niveau que le GPU detient, dont le texel a la taille d'un
		/// texel de la carte de joints : 1 quand la carte fait la moitie de la
		/// texture, davantage pour une texture de plus de 4096.</summary>
		private static float BaseLodOf(Texture source, RenderTexture seam)
		{
			var source2D = source as Texture2D;
			var mips = source2D != null ? Mathf.Max(1, source2D.mipmapCount) : 1;
			var top = Mathf.Clamp(QualitySettings.masterTextureLimit, 0, mips - 1);
			var held = Mathf.Max(1, source.width >> top);
			return Mathf.Max(0f, Mathf.Log(held / (float)Mathf.Max(1, seam.width), 2f));
		}

		private static RenderTexture SeamMapFor(Texture source)
		{
			if (source == null || seamMapUnavailable) {
				return null;
			}
			RenderTexture rt;
			if (seamMaps.TryGetValue(source, out rt) && rt != null) {
				if (rt.IsCreated()) {
					return rt;
				}
				// Contenu perdu avec le peripherique graphique : a recuire.
				UnityEngine.Object.Destroy(rt);
				seamMaps.Remove(source);
			}
			// Une cuisson par image : un vaisseau de tuiles en demande une par
			// texture au meme instant (onze pour la coque du Starship SEP), et
			// chacune coute environ 500 lectures par texel.
			if (Time.frameCount == lastSeamBakeFrame) {
				return null;
			}
			if (seamMapMaterial == null) {
				var shader = LosketBootstrap.GetShader("Losket/SeamMap");
				if (shader == null) {
					seamMapUnavailable = true;
					LosketBootstrap.Log("Shader Losket/SeamMap absent du bundle : motif Tuiles sans carte de joints");
					return null;
				}
				seamMapMaterial = new Material(shader);
			}
			lastSeamBakeFrame = Time.frameCount;

			// Niveau de mip lu par la pre-passe : le plus fin que le GPU detient.
			// Le reglage "qualite des textures" de KSP (masterTextureLimit) en
			// retire les premiers niveaux sans changer width/height ; au-dela de
			// 4096 on descend d'autant de niveaux qu'il faut pour que la carte
			// (2048 au plus) garde un texel pour deux texels lus.
			var source2D = source as Texture2D;
			var mips = source2D != null ? Mathf.Max(1, source2D.mipmapCount) : 1;
			var top = Mathf.Clamp(QualitySettings.masterTextureLimit, 0, mips - 1);
			var lod = top;
			while (lod < mips - 1 && (Mathf.Max(source.width, source.height) >> lod) > 4096) {
				lod++;
			}
			var srcW = Mathf.Max(1, source.width >> lod);
			var srcH = Mathf.Max(1, source.height >> lod);
			var w = Mathf.Clamp(srcW / 2, 64, 2048);
			var h = Mathf.Clamp(srcH / 2, 64, 2048);

			// Pre-passe : deux canaux, demi-flottants si possible (le shader
			// ramene ses valeurs dans 0..1, une cible 8 bits reste utilisable).
			var preFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)
				? RenderTextureFormat.RGHalf
				: SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
					? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
			var pre = new RenderTexture(w, h, 0, preFormat, RenderTextureReadWrite.Linear) {
				name = "losketSeamPre",
				useMipMap = false,
				filterMode = FilterMode.Bilinear,
				wrapMode = source.wrapMode,
			};
			pre.Create();

			// Deux canaux : le joint, et le joint s'il est sombre (voir le
			// shader). Valeurs lineaires, jamais de conversion sRGB.
			var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16)
				? RenderTextureFormat.RG16 : RenderTextureFormat.ARGB32;
			// Sortie du detecteur, avant lissage : meme format, sans mipmaps.
			var raw = new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear) {
				name = "losketSeamRaw",
				useMipMap = false,
				filterMode = FilterMode.Bilinear,
				wrapMode = source.wrapMode,
			};
			raw.Create();
			rt = new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear) {
				name = "losketSeamMap:" + source.name,
				useMipMap = true,
				autoGenerateMips = true,
				filterMode = FilterMode.Trilinear,
				wrapMode = source.wrapMode,
			};
			rt.Create();

			// Le niveau lu se compte depuis le premier niveau que le GPU detient.
			seamMapMaterial.SetFloat("_SeamSrcLod", lod - top);
			seamMapMaterial.SetVector("_SeamSrcTexel", new Vector4(1f / srcW, 1f / srcH, 0f, 0f));
			// Graphics.Blit laisse sa cible active : on rend la main a celle
			// qui l'etait, la pre-passe ne doit pas rester active une fois
			// liberee.
			var previous = RenderTexture.active;
			Graphics.Blit(source, pre, seamMapMaterial, 0);
			Graphics.Blit(pre, raw, seamMapMaterial, 1);
			Graphics.Blit(raw, rt, seamMapMaterial, 2);
			RenderTexture.active = previous;
			pre.Release();
			UnityEngine.Object.Destroy(pre);
			raw.Release();
			UnityEngine.Object.Destroy(raw);

			seamMaps[source] = rt;
			seamGrids[source] = LosketRustSource.ReadGrid(rt);
			LosketBootstrap.Log("Carte de joints cuite pour '" + source.name + "' (" + w + "x" + h +
				", texture " + source.width + "x" + source.height + " lue au mip " + lod + ")");
			return rt;
		}

		private static Vector3 LongestAxis(Vector3 size)
		{
			if (size.y >= size.x && size.y >= size.z) {
				return Vector3.up;
			}
			return size.x >= size.z ? Vector3.right : Vector3.forward;
		}
	}
}
