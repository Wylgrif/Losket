using System;
using KSP.Localization;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Accumulation de brulure en vol, et porteur du style visuel de la piece.
	///
	/// Le flux thermique convectif suit la loi de Sutton-Graves, q = k*sqrt(rho)*v^3 :
	/// le cube de la vitesse garantit qu'un vol lent n'accumule jamais rien, sans
	/// seuil de vitesse arbitraire.
	///
	/// Etat par piece : une dose scalaire (integrale saturante -> noircissement),
	/// un vecteur d'accumulation directionnelle en espace piece (rentree stable =
	/// brulure orientee, tumble = brulure uniforme), et la temperature de peau
	/// maximale atteinte (-> LUT de revenu). Le tout persiste dans le .sfs.
	///
	/// Interface (cahier des charges) : le PAW de l'editeur porte "Affecte par"
	/// (rien / brulure / poussiere / les deux, defaut pris dans les reglages de
	/// partie), un choix de preregle, et un bouton ouvrant la fenetre de
	/// reglages avances (LosketStyleWindow). La teinte du revenu vient toujours
	/// de la LUT : le seul controle utilisateur est son intensite.
	/// </summary>
	public class ModuleLosketBurn : PartModule
	{
		private const string Group = "Losket";
		private const string GroupTitle = "#LOC_Losket_Group";

		// --- Reglages physiques, surchargables par ModuleManager (pas d'UI) ---

		/// <summary>Constante de Sutton-Graves simplifiee (W/m2 par sqrt(kg/m3)*(m/s)^3).</summary>
		[KSPField] public float suttonGravesK = 1.83e-4f;

		/// <summary>Flux (W/m2) en dessous duquel rien ne s'accumule.</summary>
		[KSPField] public float fluxThreshold = 5000f;

		/// <summary>Dose (J/m2) donnant ~63 % de noircissement.</summary>
		[KSPField] public float doseScale = 2e7f;

		/// <summary>Temperature de peau (K) ou le revenu commence.</summary>
		[KSPField] public float temperMin = 400f;

		/// <summary>Temperature de peau (K) ou le revenu sature.</summary>
		[KSPField] public float temperMax = 650f;

		// --- Etat physique persistant ---

		[KSPField(isPersistant = true)] public float dose;
		[KSPField(isPersistant = true)] public float peakSkinTemp;
		[KSPField(isPersistant = true)] public Vector3 dirAccum = Vector3.zero;

		// --- Repere motif persistant ---
		// Position et orientation de la piece dans le repere du vaisseau,
		// capturees UNE FOIS au premier vol puis figees : le motif de bruit y
		// est echantillonne, donc continu entre pieces voisines (meme repere
		// capture) et definitivement colle a la piece. Un docking ulterieur ne
		// change rien : chaque vaisseau garde le repere qu'il a capture, la
		// seule couture est au port d'amarrage — les deux ont brule separement.

		[KSPField(isPersistant = true)] public bool patternFrameSet;
		[KSPField(isPersistant = true)] public Vector3 patternFramePos = Vector3.zero;
		[KSPField(isPersistant = true)] public Quaternion patternFrameRot = Quaternion.identity;

		// Fenetre du gradient d'etalement, en espace motif, a l'echelle du
		// vaisseau ENTIER : sans elle, chaque maillage refait son degrade de son
		// propre bord au vent a son propre bord oppose, et les joints font des
		// marches d'escalier. Recalculee pendant que la piece accumule (le depot
		// est en cours, son evolution est physique), figee des que la brulure
		// s'arrete : ni scintillement, ni saut au staging ou au docking.
		// Negatif = jamais calculee (repli : fenetre du maillage).

		[KSPField(isPersistant = true)] public float patternWindowMin;
		[KSPField(isPersistant = true)] public float patternWindowRange = -1f;

		// Repere de coque d'un vaisseau de tuiles (LosketHull), en espace motif :
		// il dit ou est le dos du nez, seul endroit ou l'inox garde un film
		// d'oxyde visible. Mesure une fois, au premier rendu en vol, puis fige
		// comme le reste : perdre ou larguer une piece ne deplace pas les
		// marques. Rayon negatif = jamais mesure.

		[KSPField(isPersistant = true)] public Vector3 hullTip = Vector3.zero;
		[KSPField(isPersistant = true)] public Vector3 hullAxis = Vector3.up;
		[KSPField(isPersistant = true)] public float hullRadius = -1f;
		private int hullRetryFrame;

		// --- Enveloppe de depot (pieces deployables, voir LosketEnvelope) ---

		[KSPField(isPersistant = true)] public int envState;
		[KSPField(isPersistant = true)] public Vector3 envMin = Vector3.zero;
		[KSPField(isPersistant = true)] public Vector3 envMax = Vector3.zero;

		private LosketStowage stowage;
		private int envTick;

		// --- Interface utilisateur ---

		/// <summary>Cle stable, vide = suivre le defaut des reglages de partie.</summary>
		[KSPField(isPersistant = true, guiActiveEditor = true,
			guiName = "#LOC_Losket_AffectedBy",
			groupName = Group, groupDisplayName = GroupTitle),
		 UI_ChooseOption]
		public string affectedBy = "";

		[KSPField(isPersistant = true, guiActiveEditor = true,
			guiName = "#LOC_Losket_Preset",
			groupName = Group, groupDisplayName = GroupTitle),
		 UI_ChooseOption]
		public string presetName = LosketKeys.PresetSoot;

		/// <summary>Type de bouclier du preregle Tuiles (LosketKeys.Shield*).
		/// La ligne n'apparait dans le menu que lorsque ce preregle est choisi
		/// (UpdateShieldField) ; la changer reapplique le preregle.</summary>
		[KSPField(isPersistant = true, guiActiveEditor = false,
			guiName = "#LOC_Losket_TileShield",
			groupName = Group, groupDisplayName = GroupTitle),
		 UI_ChooseOption]
		public string tileShield = LosketKeys.ShieldFlight15;

		/// <summary>Motif Tuiles : les maillages de la piece qui ne portent pas
		/// de tuiles (inox nu) prennent le style du preregle Metal, ceux du
		/// bouclier gardent le leur (BurnParams.MetalParts). Decoche : toute la
		/// piece suit le style du bouclier, comme avant cette option. Vrai par
		/// defaut, y compris pour les pieces deja posees : c'est ce que le
		/// joueur attend d'un Starship. La ligne n'apparait dans le menu que
		/// sous le motif Tuiles (UpdateShieldField) ; ce n'est pas un reglage
		/// du style : aucun preregle ne la touche.</summary>
		[KSPField(isPersistant = true, guiActiveEditor = false,
			guiName = "#LOC_Losket_MetalParts",
			groupName = Group, groupDisplayName = GroupTitle),
		 UI_Toggle(enabledText = "#LOC_Losket_MetalParts_Metal",
			disabledText = "#LOC_Losket_MetalParts_Shield",
			affectSymCounterparts = UI_Scene.Editor)]
		public bool tileMetalParts = true;

		[KSPField(guiActive = true, guiName = "#LOC_Losket_BurnAccum", guiFormat = "P0",
			groupName = Group, groupDisplayName = GroupTitle)]
		public float burnDisplay;

		// --- Style persistant, edite par la fenetre de reglages ---

		[KSPField(isPersistant = true)] public float sootR = 0.05f;
		[KSPField(isPersistant = true)] public float sootG = 0.048f;
		[KSPField(isPersistant = true)] public float sootB = 0.045f;
		[KSPField(isPersistant = true)] public float temperIntensity = 0.15f;
		[KSPField(isPersistant = true)] public float sharpness = 1.3f;
		[KSPField(isPersistant = true)] public float streak = 1f;
		[KSPField(isPersistant = true)] public float noiseScale = 3f;
		[KSPField(isPersistant = true)] public float pattern;
		[KSPField(isPersistant = true)] public float bleach;

		/// <summary>Reflets eteints par le depot : la suie mate la surface a
		/// proportion de sa couverture. Faux pour un metal qui reste poli sous
		/// sa brulure. La poussiere est toujours mate, le revenu jamais.</summary>
		[KSPField(isPersistant = true)] public bool matte = true;

		// --- Motif Tuiles (pattern = 2), voir docs/traces-starship.md ---
		// Taille des tuiles (m, cellules du tirage des fuites), part des joints
		// qui fuient, part des tuiles cassees, portee des trainees (m),
		// demi-angle d'eventail (deg), usure des bords. Les joints eux-memes
		// sont lus dans la texture de la piece.
		[KSPField(isPersistant = true)] public float tileSize = 0.25f;
		[KSPField(isPersistant = true)] public float tileLeak = 0.16f;
		[KSPField(isPersistant = true)] public float tileBroken = 0.01f;
		[KSPField(isPersistant = true)] public float tileLength = 1.5f;
		[KSPField(isPersistant = true)] public float tileFan = 6f;
		[KSPField(isPersistant = true)] public float tileEdgeWear = 1f;
		// Type de bouclier : 0 = vol 13, 1 = vol 15. Zero par defaut : une
		// piece ou un preregle enregistres avant l'arrivee des types gardent
		// l'aspect qu'ils avaient. C'est le preregle Tuiles qui pose 1.
		[KSPField(isPersistant = true)] public float tileStyle;

		// Graine des tirages du motif Tuiles : ou les joints fuient, ou une
		// tuile a saute. Ces tirages se font par endroit de la texture ; sans
		// graine, toutes les pieces d'un meme modele portaient leurs marques
		// aux memes endroits, a chaque vol. Tiree a chaque remise a neuf (pas
		// de tir, nettoyage) : chaque vol a ses defauts, et ils ne bougent plus
		// tant que la piece garde sa brulure. Zero = tirages d'origine : c'est
		// ce que gardent l'apercu de l'editeur et les pieces deja brulees au
		// moment de la mise a jour.
		[KSPField(isPersistant = true)] public float tileSeed;

		/// <summary>Multiple de 16 : les tirages du shader ajoutent la graine
		/// a un sel entier inferieur a 16, deux graines ne se recouvrent pas.</summary>
		private static float NewTileSeed()
		{
			return 16f * UnityEngine.Random.Range(1, 256);
		}

		// --- Variante de piece (ModulePartVariants) ---
		// Passer une piece en variante metal (ReStock : nom "Metallic", theme
		// "Metal") la fait basculer au preregle Metal ; la quitter alors que
		// le preregle Metal est encore en place ramene au preregle Suie. Seul
		// un vrai changement dans l'editeur compte : le chargement d'un
		// vaisseau ou d'un .craft ne touche jamais au preregle choisi.

		/// <summary>Noms ou themes de variantes consideres comme du metal nu,
		/// separes par des virgules, sans tenir compte de la casse. Surchargable
		/// par ModuleManager.</summary>
		[KSPField] public string metalVariants = "Metal,Metallic";

		/// <summary>Derniere variante vue dans l'editeur, et si elle comptait
		/// comme metal : la bascule ne reagit qu'a un changement.</summary>
		[KSPField(isPersistant = true)] public string lastVariant = "";
		[KSPField(isPersistant = true)] public bool lastVariantMetal;

		// --- Piece "tuiles" de Procedural Tiled Heatshield (LosketTiledShield) ---
		// Passe a TiledShieldSetup une fois que la piece a recu ses reglages
		// par defaut (preregle Tuiles, "Affecte par" de la partie) : les choix
		// du joueur ne sont plus touches ensuite. Reste a zero tant que le
		// reglage est decoche, pour s'appliquer s'il le recoche.
		[KSPField(isPersistant = true)] public int tiledShieldSetup;
		private const int TiledShieldSetup = 1;

		// --- Config automatique de la piece (noeud LOSKET, voir LosketPartConfig) ---
		// Vrai une fois que la piece a recu ses reglages d'origine : sa config
		// si elle en a une, sinon le preregle des nouvelles pieces. Les choix
		// du joueur ne sont plus touches ensuite. Enregistre, et recopie par
		// Unity sur une copie (alt+clic, symetrie) : la copie garde le style de
		// son modele au lieu de revenir a la config.
		[KSPField(isPersistant = true)] public bool autoConfigured;

		// --- Brulure posee dans l'editeur (outil de developpement) ---
		// Vrai : la brulure que porte la piece vient de l'apercu de l'editeur
		// (BakePreview) et survit au pas de tir, qui sinon remet toute
		// piece a neuf. Retombe a faux au premier nettoyage.
		[KSPField(isPersistant = true)] public bool bakedBurn;

		/// <summary>Module "tuiles" du mod sur cette piece, null sur toutes les
		/// autres, et ce qu'on retient de lui pour remplacer sa brulure.</summary>
		private PartModule tiledDecal;
		private LosketTiledShield.DecalState tiledState;

		private LosketOverlayRig rig;
		private Shader shader;
		/// <summary>Etat de l'apercu (LosketPreview, commun a tout le vaisseau)
		/// tel que le bouton du menu de cette piece l'annonce.</summary>
		private bool previewLabelled;
		private ModulePartVariants variants;

		// Voisins directs (parent + enfants) porteurs du module, pour lisser la
		// teinte du revenu. Rafraichi periodiquement : l'arbre de pieces change
		// au staging et au docking.
		private readonly System.Collections.Generic.List<ModuleLosketBurn> neighbours =
			new System.Collections.Generic.List<ModuleLosketBurn>();
		private int neighboursFrame = -1000;

		/// <summary>Matrice piece -> repere motif, pour ce module et la poussiere.</summary>
		public Matrix4x4 PatternMatrix
		{
			get
			{
				return patternFrameSet
					? Matrix4x4.TRS(patternFramePos, patternFrameRot, Vector3.one)
					: Matrix4x4.identity;
			}
		}

		/// <summary>
		/// Capture le repere du vaisseau si ce n'est pas deja fait. Appelee
		/// avant tout rendu en vol ; sans effet une fois la capture posee.
		/// </summary>
		public void EnsurePatternFrame()
		{
			if (patternFrameSet || vessel == null || vessel.rootPart == null) {
				return;
			}
			var root = vessel.rootPart.transform;
			patternFramePos = root.InverseTransformPoint(part.transform.position);
			patternFrameRot = Quaternion.Inverse(root.rotation) * part.transform.rotation;
			patternFrameSet = true;
		}

		/// <summary>Piece d'un vaisseau de tuiles : elle compte dans la mesure de
		/// la coque (LosketHull). Pas une plaque de Procedural Tiled Heatshield,
		/// posee sur une coque qui n'est pas la sienne.</summary>
		internal bool CarriesTiles
		{
			get { return pattern > 1.5f && tiledDecal == null; }
		}

		/// <summary>Repere de coque mesure, et credible : une sauvegarde peut
		/// porter une coque de plusieurs kilometres, prise sur un objet geant
		/// accroche au vaisseau par un autre mod. Elle est alors remesuree.</summary>
		private bool HullKnown
		{
			get { return hullRadius > 0f && hullRadius <= LosketHull.MaxSize; }
		}

		/// <summary>Mesure le repere de coque si ce n'est pas deja fait. Sans
		/// coque trouvee, nouvel essai quelques secondes plus tard : les modules
		/// des autres pieces peuvent ne pas etre encore prets.</summary>
		private void EnsureHull()
		{
			if (HullKnown || !CarriesTiles || !patternFrameSet || vessel == null ||
			    Time.frameCount < hullRetryFrame) {
				return;
			}
			hullRetryFrame = Time.frameCount + 240;
			var hull = LosketHull.Measure(vessel.parts);
			if (!hull.Known) {
				return;
			}
			hull = hull.In(PatternMatrix * part.transform.worldToLocalMatrix);
			hullTip = hull.Tip;
			hullAxis = hull.Axis;
			hullRadius = hull.Radius;
		}

		public bool BurnEnabled
		{
			get {
				return affectedBy == LosketKeys.AffectedBurn ||
				       affectedBy == LosketKeys.AffectedBoth;
			}
		}

		public bool DustEnabled
		{
			get {
				return affectedBy == LosketKeys.AffectedDust ||
				       affectedBy == LosketKeys.AffectedBoth;
			}
		}

		/// <summary>Remise a neuf de la brulure (nettoyage EVA, pre-lancement).</summary>
		public void Clean()
		{
			dose = 0f;
			peakSkinTemp = 0f;
			dirAccum = Vector3.zero;
			patternWindowMin = 0f;
			patternWindowRange = -1f;
			hullRadius = -1f;
			envState = LosketEnvelope.None;
			tileSeed = NewTileSeed();
			bakedBurn = false;
		}

		/// <summary>
		/// Nettoyage par un ingenieur en EVA : bouton du menu de piece, visible
		/// seulement quand un ingenieur est a portee ET que la piece porte
		/// quelque chose. Efface brulure et poussiere ensemble - on nettoie une
		/// piece, pas un effet.
		///
		/// KSP mesure unfocusedRange entre le kerbal et le PIVOT de la piece
		/// (UIPartActionWindow.CanActivateEvent) : sur un gros reservoir le
		/// kerbal touche la paroi sans jamais etre a 4 m du pivot. On laisse
		/// donc ce test passer (portee large) et on mesure nous-memes la
		/// distance a la surface (boite englobante des renderers).
		/// </summary>
		[KSPEvent(guiActive = false, guiActiveEditor = false, guiActiveUnfocused = true,
			externalToEVAOnly = true, unfocusedRange = 100f, guiName = "#LOC_Losket_Clean",
			groupName = Group, groupDisplayName = GroupTitle)]
		public void CleanPart()
		{
			// Pas d'effet de particules : essaye (bouffee, puis grains par
			// maillage), les boites d'emission restaient lisibles autour des
			// formes courbes. Le fondu seul est plus credible.
			BeginCleanFade();
			if (dustModule != null && dustModule.IsDirty) {
				dustModule.BeginCleanFade();
			}
			if (exhaustModule != null && exhaustModule.IsDirty) {
				exhaustModule.BeginCleanFade();
			}
		}

		/// <summary>Duree du fondu de nettoyage (s) : le depot s'efface
		/// pendant que les particules s'echappent, au lieu de disparaitre net.</summary>
		public const float CleanFadeTime = 1.5f;

		private float cleanFade = -1f;
		private float cleanDoseStart;
		private Vector3 cleanDirStart;

		public bool IsCleaning
		{
			get { return cleanFade > 0f; }
		}

		public void BeginCleanFade()
		{
			cleanFade = CleanFadeTime;
			cleanDoseStart = dose;
			cleanDirStart = dirAccum;
		}

		/// <summary>Fait avancer le fondu ; la dose retombe lineairement puis
		/// Clean() finalise l'etat persistant.</summary>
		private void TickCleanFade()
		{
			if (cleanFade <= 0f) {
				return;
			}
			cleanFade -= Time.deltaTime;
			if (cleanFade <= 0f) {
				Clean();
			} else {
				// Dose et direction decroissent ensemble : dirAccum/dose (la
				// stabilite de rentree) reste constant pendant le fondu.
				var f = cleanFade / CleanFadeTime;
				dose = cleanDoseStart * f;
				dirAccum = cleanDirStart * f;
			}
		}

		private ModuleLosketDust dustModule;
		private ModuleLosketExhaust exhaustModule;

		// Un seul test par image pour tout le vaisseau : "le vaisseau actif
		// est-il un ingenieur en EVA ?" Chaque piece lit le resultat.
		private static int evaCheckFrame = -1;
		private static bool evaEngineerActive;

		private static bool EvaEngineerActive()
		{
			if (evaCheckFrame == Time.frameCount) {
				return evaEngineerActive;
			}
			evaCheckFrame = Time.frameCount;
			evaEngineerActive = false;
			var active = FlightGlobals.ActiveVessel;
			if (active == null || !active.isEVA || active.parts.Count == 0) {
				return false;
			}
			var crew = active.parts[0].protoModuleCrew;
			if (crew == null || crew.Count == 0 || crew[0].experienceTrait == null) {
				return false;
			}
			// Config.Name et non TypeName : ce dernier renvoie le titre localise
			// ("Ingenieur" en francais), qui ne vaut jamais "Engineer".
			var config = crew[0].experienceTrait.Config;
			evaEngineerActive = config != null && config.Name == "Engineer";
			return evaEngineerActive;
		}

		/// <summary>Distance a la surface de la piece (m) sous laquelle un
		/// ingenieur peut nettoyer.</summary>
		private const float CleanReach = 3.5f;

		private bool cleanInReach;

		private void UpdateCleanButton()
		{
			var evt = Events["CleanPart"];
			var dirty = dose > 0f || (dustModule != null && dustModule.IsDirty) ||
			            (exhaustModule != null && exhaustModule.IsDirty);
			var cleaning = IsCleaning || (dustModule != null && dustModule.IsCleaning) ||
			               (exhaustModule != null && exhaustModule.IsCleaning);
			if (!dirty || cleaning || !EvaEngineerActive()) {
				evt.guiActiveUnfocused = false;
				cleanInReach = false;
				return;
			}
			// La boite englobante coute quelques renderers a parcourir : on ne
			// la recalcule que dix fois par seconde environ, en etale. Bouton
			// masque compris : c'est le cas de toutes les pieces sales hors de
			// portee, qui la recalculaient a chaque image.
			if ((Time.frameCount + (GetInstanceID() & 0xFF)) % 6 == 0) {
				var evaPos = FlightGlobals.ActiveVessel.transform.position;
				cleanInReach = part.GetPartRendererBound().SqrDistance(evaPos) <
				               CleanReach * CleanReach;
			}
			evt.guiActiveUnfocused = cleanInReach;
		}

		/// <summary>Noircissement 0..1 derive de la dose (integrale saturante).</summary>
		private float BurnMag
		{
			get { return 1f - Mathf.Exp(-dose / doseScale); }
		}

		public override void OnStart(StartState state)
		{
			// Sauvegardes anterieures a la localisation : les libelles francais
			// etaient stockes en clair.
			affectedBy = LosketKeys.MigrateAffected(affectedBy);
			presetName = LosketKeys.MigratePreset(presetName);

			// Une piece au preregle Tuiles affiche le type qu'elle porte
			// vraiment : vol 13 pour celles d'avant les types de bouclier.
			if (presetName == LosketKeys.PresetTiles) {
				tileShield = tileStyle > 0.5f
					? LosketKeys.ShieldFlight15 : LosketKeys.ShieldFlight13;
			} else if (System.Array.IndexOf(LosketKeys.ShieldOptions, tileShield) < 0) {
				tileShield = LosketKeys.ShieldFlight15;
			}

			// Les pieces posees avant l'installation du mod (ou jamais editees)
			// suivent le defaut global des reglages de partie, restreint par la
			// config de la piece si elle en a une (noeud LOSKET).
			if (string.IsNullOrEmpty(affectedBy)) {
				affectedBy = LosketPartConfig.Affected(part, LosketSettings.DefaultAffectedKey());
			}

			// Piece "tuiles" de Procedural Tiled Heatshield. La premiere fois que
			// Losket la prend en charge, elle recoit ses reglages par defaut :
			//  - le preregle Tuiles, si elle en est encore au preregle d'origine
			//    (un autre choix deja fait par le joueur est garde) ;
			//  - le "Affecte par" de la partie, comme une piece que l'on vient de
			//    poser. Jusque-la ce reglage ne faisait rien sur une piece
			//    "tuiles" (en vol elle ne porte aucun maillage a elle) : sa valeur
			//    n'est que le defaut du jour ou elle a ete posee, souvent
			//    "Poussiere" chez qui avait coupe la brulure pour laisser faire
			//    le mod. Sans cette remise a jour, ses tuiles ne bruleraient pas.
			tiledDecal = LosketTiledShield.DecalOf(part);
			if (tiledDecal != null) {
				tiledState = new LosketTiledShield.DecalState();
				if (tiledShieldSetup < TiledShieldSetup && LosketTiledShield.Active) {
					tiledShieldSetup = TiledShieldSetup;
					if (presetName == LosketKeys.PresetSoot) {
						ApplyPreset(LosketKeys.PresetTiles);
					}
					affectedBy = LosketSettings.DefaultAffectedKey();
				}
			}

			// Piece que Losket decouvre sans qu'elle sorte de la liste de
			// l'editeur : vaisseau enregistre ou lance avant que le mod ne la
			// connaisse, vaisseau cree par le jeu. Elle recoit la config de sa
			// piece si elle en a une ; sinon elle garde Suie, comme avant. Une
			// piece chargee avec ses reglages Losket n'est pas touchee.
			if (!autoConfigured && !loadedFromFile && tiledDecal == null) {
				autoConfigured = true;
				ApplyPartConfig();
			}

			shader = LosketOverlayRig.FindForwardShader();

			// Le diagnostic de rendu suit l'option "Curseurs de developpement".
			var settings = LosketSettings.Instance;
			Events["DumpRenderState"].guiActive = settings != null && settings.interfaceDev;

			if (HighLogic.LoadedSceneIsFlight) {
				// Remise a zero au pre-lancement : un vaisseau qui part du pas de
				// tir est toujours propre. C'est aussi la garantie "recuperation
				// = nettoyage" du cahier des charges, quel que soit le chemin par
				// lequel le vaisseau revient dans l'editeur (inventaire, mods de
				// construction, .craft sauve en vol). Seule exception : la brulure
				// posee expres dans l'editeur depuis l'apercu (BakePreview), qui
				// est la pour etre vue en vol.
				if (vessel != null && vessel.situation == Vessel.Situations.PRELAUNCH && !bakedBurn) {
					Clean();
				}
				// Piece propre qui n'est pas passee par le pas de tir (vaisseau
				// deja en vol a la mise a jour, assemblage en orbite) : elle
				// tire sa graine ici. Une piece deja brulee garde ses marques.
				if (tileSeed <= 0f && dose <= 0f) {
					tileSeed = NewTileSeed();
				}
				dustModule = part.FindModuleImplementing<ModuleLosketDust>();
				stowage = LosketStowage.For(part);
				exhaustModule = part.FindModuleImplementing<ModuleLosketExhaust>();
			}

			if (HighLogic.LoadedSceneIsEditor) {
				// Les libelles traduits sont poses ici et non dans l'attribut :
				// la langue n'est connue qu'au chargement du jeu.
				var affected = Fields["affectedBy"].uiControlEditor as UI_ChooseOption;
				if (affected != null) {
					affected.options = LosketKeys.AffectedOptions;
					affected.display = LosketKeys.AffectedDisplay();
				}

				var preset = Fields["presetName"].uiControlEditor as UI_ChooseOption;
				if (preset != null) {
					preset.onFieldChanged = OnPresetChanged;
					// Pieces en symetrie : KSP recopie presetName sur les
					// contreparties puis n'appelle QUE onSymmetryFieldChanged
					// (UIPartActionFieldItem.SetSymCounterpartValue). Sans ce
					// branchement elles affichaient le nouveau preregle en
					// gardant les valeurs de l'ancien.
					preset.onSymmetryFieldChanged = OnPresetChanged;
				}
				var shield = Fields["tileShield"].uiControlEditor as UI_ChooseOption;
				if (shield != null) {
					shield.options = LosketKeys.ShieldOptions;
					shield.display = LosketKeys.ShieldDisplay();
					shield.onFieldChanged = OnShieldChanged;
					shield.onSymmetryFieldChanged = OnShieldChanged;
				}
				Fields["tileShield"].guiActiveEditor = presetName == LosketKeys.PresetTiles;
				Fields["tileMetalParts"].guiActiveEditor = ShowMetalParts;

				RefreshPresetChoices();
				LosketUserPresets.Changed += RefreshPresetChoices;

				variants = part.FindModuleImplementing<ModulePartVariants>();
				if (variants != null) {
					// Point de depart : la variante courante, memorisee sans rien
					// appliquer. ModulePartVariants rejoue sa variante dans son
					// propre OnStart ; elle sera egale et ne declenchera rien.
					if (string.IsNullOrEmpty(lastVariant)) {
						RememberVariant(CurrentVariant());
					}
					GameEvents.onEditorVariantApplied.Add(OnVariantApplied);
				}

				previewLabelled = LosketPreview.Active;
				Events["ToggleEditorPreview"].guiName = Localizer.Format(previewLabelled
					? "#LOC_Losket_PreviewHide" : "#LOC_Losket_PreviewShow");
			}
		}

		private void OnPresetChanged(BaseField field, object oldValue)
		{
			if (presetName != LosketKeys.PresetCustom) {
				ApplyPreset(presetName);
			}
		}

		/// <summary>Type de bouclier change dans le menu (ou recopie par KSP
		/// sur une contrepartie de symetrie) : le preregle Tuiles se reapplique
		/// avec les valeurs de ce type.</summary>
		private void OnShieldChanged(BaseField field, object oldValue)
		{
			if (presetName == LosketKeys.PresetTiles) {
				ApplyPreset(LosketKeys.PresetTiles);
			}
		}

		/// <summary>
		/// La ligne "Bouclier" du menu n'existe que pour le preregle Tuiles.
		/// Le preregle change par bien des chemins (menu, symetrie, fenetre de
		/// reglages, variante de piece, preregle du joueur supprime) : plutot
		/// que de les suivre un par un, on compare a chaque image dans
		/// l'editeur. Le menu ne se reconstruit que lorsque l'etat bascule.
		/// </summary>
		private void UpdateShieldField()
		{
			var field = Fields["tileShield"];
			var show = presetName == LosketKeys.PresetTiles;
			// "Parties metalliques" suit le motif et non le preregle : elle
			// vaut aussi pour un style Personnalise ou un preregle du joueur
			// au motif Tuiles.
			var metal = Fields["tileMetalParts"];
			var showMetal = ShowMetalParts;
			if (field == null || metal == null ||
			    (field.guiActiveEditor == show && metal.guiActiveEditor == showMetal)) {
				return;
			}
			field.guiActiveEditor = show;
			metal.guiActiveEditor = showMetal;
			MonoUtilities.RefreshPartContextWindow(part);
		}

		/// <summary>La ligne "Parties metalliques" a un sens : motif Tuiles,
		/// sur une piece qui porte ses propres maillages. Une piece "tuiles"
		/// de Procedural Tiled Heatshield n'a que des tuiles.</summary>
		private bool ShowMetalParts
		{
			get { return CarriesTiles; }
		}

		// --- Suivi de la variante de piece ---

		private PartVariant CurrentVariant()
		{
			if (variants == null || variants.variantList == null) {
				return null;
			}
			int i = variants.GetCurrentVariantIndex();
			return i >= 0 && i < variants.variantList.Count ? variants.variantList[i] : null;
		}

		private void RememberVariant(PartVariant v)
		{
			lastVariant = v != null ? (v.Name ?? "") : "";
			lastVariantMetal = IsMetalVariant(v);
		}

		/// <summary>Vrai si le nom interne ou le theme de la variante figure
		/// dans metalVariants. Jamais le libelle affiche : il est traduit.</summary>
		private bool IsMetalVariant(PartVariant v)
		{
			if (v == null || string.IsNullOrEmpty(metalVariants)) {
				return false;
			}
			foreach (var raw in metalVariants.Split(',')) {
				var key = raw.Trim();
				if (key.Length == 0) {
					continue;
				}
				if (string.Equals(key, v.Name, StringComparison.OrdinalIgnoreCase)
					|| string.Equals(key, v.themeName, StringComparison.OrdinalIgnoreCase)) {
					return true;
				}
			}
			return false;
		}

		/// <summary>
		/// Variante changee dans l'editeur (sur cette piece ; KSP rejoue
		/// l'evenement sur chaque contrepartie de symetrie). Entrer dans une
		/// variante metal applique le preregle Metal, sauf si le joueur a un
		/// reglage Personnalise ou un preregle a lui : ce choix-la est garde.
		/// En sortir, avec le preregle Metal encore en place, ramene a Suie.
		/// </summary>
		private void OnVariantApplied(Part p, PartVariant variant)
		{
			if (p != part || variant == null) {
				return;
			}
			var name = variant.Name ?? "";
			if (name == lastVariant) {
				return;
			}
			bool wasMetal = lastVariantMetal;
			bool isMetal = IsMetalVariant(variant);
			RememberVariant(variant);
			if (isMetal == wasMetal) {
				return;
			}
			// Un preregle du joueur est un choix a garder, sauf s'il n'est la
			// que parce que c'est le preregle par defaut des reglages.
			var fallback = LosketSettings.DefaultPresetKey();
			bool deliberate = presetName == LosketKeys.PresetCustom
				|| (LosketKeys.IsUserPreset(presetName) && presetName != fallback);
			if (isMetal && !deliberate && presetName != LosketKeys.PresetMetal) {
				ApplyPreset(LosketKeys.PresetMetal);
			} else if (!isMetal && presetName == LosketKeys.PresetMetal) {
				// Retour au preregle par defaut des reglages (Suie d'origine) ;
				// s'il est lui-meme Metal, la piece n'a pas a changer.
				if (fallback == LosketKeys.PresetMetal) {
					return;
				}
				ApplyPreset(fallback);
			} else {
				return;
			}
			MonoUtilities.RefreshPartContextWindow(part);
		}

		/// <summary>
		/// Reconstruit la liste "Preregle" du PAW : preregles livres, ceux
		/// enregistres par le joueur, Personnalise. Une piece dont le preregle
		/// enregistre a ete supprime passe a Personnalise : ses valeurs sont
		/// persistees a part, rien n'est perdu.
		/// </summary>
		private void RefreshPresetChoices()
		{
			var preset = Fields["presetName"].uiControlEditor as UI_ChooseOption;
			if (preset == null) {
				return;
			}
			preset.options = LosketKeys.PresetOptions();
			preset.display = LosketKeys.PresetDisplay();
			if (System.Array.IndexOf(preset.options, presetName) < 0) {
				presetName = LosketKeys.PresetCustom;
			}
			MonoUtilities.RefreshPartContextWindow(part);
		}

		/// <summary>Vrai si les reglages de cette piece viennent d'un fichier
		/// (vaisseau, sous-assemblage, sauvegarde) et non de la liste des
		/// pieces. Non enregistre, et Unity ne le recopie pas sur une copie.</summary>
		private bool loadedFromFile;

		public override void OnLoad(ConfigNode node)
		{
			base.OnLoad(node);
			// Le noeud du prefab ne porte que le nom du module ; celui d'une
			// piece enregistree porte ses champs persistants.
			if (node.HasValue("presetName")) {
				loadedFromFile = true;
			}
		}

		/// <summary>
		/// Reglages d'origine d'une piece que le joueur vient de sortir de la
		/// liste : la config de la piece si elle en a une (noeud LOSKET, voir
		/// LosketPartConfig), sinon le preregle par defaut des reglages
		/// (LosketSettings.defaultPreset). Sans effet sur une piece chargee
		/// depuis un fichier, qui garde les siens, ni sur une piece "tuiles" de
		/// Procedural Tiled Heatshield, dont le defaut est le preregle Tuiles
		/// (OnStart).
		/// </summary>
		public void ApplyDefaultPreset()
		{
			if (loadedFromFile ||
			    (LosketTiledShield.Active && LosketTiledShield.DecalOf(part) != null)) {
				return;
			}
			ApplyAutomatic();
		}

		/// <summary>
		/// Remet la piece aux reglages qu'elle aurait en sortant de la liste,
		/// quels que soient les siens : sa config automatique, sinon le
		/// preregle des nouvelles pieces (Tuiles pour une piece "tuiles" de
		/// Procedural Tiled Heatshield). Vrai si c'est une config de piece qui
		/// a ete appliquee.
		/// </summary>
		public bool ApplyAutomatic()
		{
			autoConfigured = true;
			if (LosketTiledShield.Active && LosketTiledShield.DecalOf(part) != null) {
				ApplyPreset(LosketKeys.PresetTiles);
				return false;
			}
			// Une config qui ne nomme pas de preregle (seulement "Affecte par",
			// ou la chaleur du jet) laisse a la piece celui des nouvelles pieces.
			var config = LosketPartConfig.For(part);
			if (config == null || config.Preset == null) {
				var key = LosketSettings.DefaultPresetKey();
				if (key != presetName) {
					ApplyPreset(key);
				}
			}
			if (config == null) {
				return false;
			}
			config.ApplyTo(this);
			return true;
		}

		/// <summary>Applique la config automatique de la piece, si elle en a
		/// une. Vrai dans ce cas.</summary>
		public bool ApplyPartConfig()
		{
			var config = LosketPartConfig.For(part);
			if (config == null) {
				return false;
			}
			config.ApplyTo(this);
			return true;
		}

		/// <summary>Vrai si la piece a une config automatique.</summary>
		public bool HasPartConfig
		{
			get { return LosketPartConfig.For(part) != null; }
		}

		/// <summary>Applique un preregle livre avec le mod, ou un preregle
		/// enregistre par le joueur ("User:nom").</summary>
		public void ApplyPreset(string name)
		{
			if (LosketKeys.IsUserPreset(name)) {
				var style = LosketUserPresets.Find(LosketKeys.UserPresetName(name));
				if (style == null) {
					return;
				}
				style.ApplyTo(this);
				presetName = name;
				return;
			}
			switch (name) {
				case LosketKeys.PresetSoot:
					// Matte, noire, bords un peu flous, pas d'irisation.
					sootR = 0.05f; sootG = 0.048f; sootB = 0.045f;
					temperIntensity = 0.15f; sharpness = 1.3f; streak = 1f;
					noiseScale = 3f; pattern = 0f; bleach = 0f; matte = true;
					break;
				case LosketKeys.PresetSootGrey:
					// Gris moyen mat, motif large et etire, sans bleu de
					// chauffe : suie plus claire et plus diffuse.
					sootR = 0.24f; sootG = 0.24f; sootB = 0.24f;
					temperIntensity = 0f; sharpness = 1.07f; streak = 16f;
					noiseScale = 6f; pattern = 0f; bleach = 0f; matte = true;
					break;
				case LosketKeys.PresetNatural:
					// Suie noire tres douce, sans revenu : le reglage "My burn" que le
					// joueur a trouve naturel sur une navette (nettete au minimum,
					// motif a 3.27, stries a 1.64), promu preregle livre.
					sootR = 0f; sootG = 0f; sootB = 0f;
					temperIntensity = 0f; sharpness = 0.5f; streak = 1.64f;
					noiseScale = 3.27f; pattern = 0f; bleach = 0f; matte = true;
					break;
				case LosketKeys.PresetMetal:
					// Gris clair, plus net, plein bleu de chauffe ; le metal reste
					// poli sous sa brulure. Valeurs dans BurnParams : elles servent
					// aussi aux parties metalliques d'une piece au motif Tuiles.
					sootR = BurnParams.MetalSootR; sootG = BurnParams.MetalSootG;
					sootB = BurnParams.MetalSootB;
					temperIntensity = BurnParams.MetalTemper;
					sharpness = BurnParams.MetalSharpness; streak = BurnParams.MetalStreak;
					noiseScale = BurnParams.MetalNoiseScale; pattern = 0f;
					bleach = BurnParams.MetalBleach; matte = false;
					break;
				case LosketKeys.PresetStreaks:
					// Trainees blanchies type Starship.
					sootR = 0.5f; sootG = 0.48f; sootB = 0.45f;
					temperIntensity = 0.3f; sharpness = 4.5f; streak = 10f;
					noiseScale = 6f; pattern = 1f; bleach = 0.85f; matte = true;
					break;
				case LosketKeys.PresetTiles:
					// Poudre blanche lachee par les joints d'un bouclier de
					// tuiles et portee en aval : le vrai Starship. Nettete et
					// echelle du motif reglent ici les filaments.
					sootR = 0.5f; sootG = 0.49f; sootB = 0.47f;
					temperIntensity = 0.3f; sharpness = 1.3f; streak = 1f;
					noiseScale = 4f; pattern = 2f; bleach = 1f; matte = true;
					if (tileShield == LosketKeys.ShieldFlight13) {
						// Vol 13 : longues trainees lachees par des zones de
						// joints. 16 % de joints : la valeur retenue par le
						// joueur en jeu sur le Starship SEP (2026-11-06).
						tileStyle = 0f;
						tileSize = 0.25f; tileLeak = 0.16f; tileBroken = 0.01f;
						tileLength = 1.5f; tileFan = 6f; tileEdgeWear = 1f;
					} else {
						// Vol 15 : toutes les tuiles cernees de blanc, coulures
						// courtes et etroites groupees par zones, voile leger,
						// coulure de rouille sous une tuile manquante. Regle
						// hors jeu sur les photos du vaisseau rattrape.
						tileStyle = 1f;
						tileSize = 0.25f; tileLeak = 0.25f; tileBroken = 0.01f;
						tileLength = 0.5f; tileFan = 5f; tileEdgeWear = 1.2f;
					}
					break;
				default:
					return;
			}
			presetName = name;
		}

		/// <summary>Appele par la fenetre quand l'utilisateur touche un curseur.</summary>
		public void MarkCustomised()
		{
			presetName = LosketKeys.PresetCustom;
		}

		[KSPEvent(guiActiveEditor = true, guiName = "#LOC_Losket_Advanced",
			groupName = Group, groupDisplayName = GroupTitle)]
		public void OpenStyleWindow()
		{
			LosketStyleWindow.Open(this);
		}

		/// <summary>
		/// Diagnostic de rendu par piece (option "Curseurs de developpement").
		/// Nomme, pour chaque overlay, le renderer d'origine et son shader :
		/// c'est ce qui permet d'identifier a distance une piece dont l'overlay
		/// est eteint par le masque alpha ou saute par le filtre d'effets
		/// lumineux.
		/// </summary>
		[KSPEvent(guiActive = true, guiActiveEditor = false, guiName = "Journaliser (Losket)",
			groupName = Group, groupDisplayName = GroupTitle)]
		public void DumpRenderState()
		{
			var id = part.partInfo.name + "#" + GetInstanceID();
			LosketBootstrap.Log("=== DumpRenderState " + id + " ===");
			// Le chemin de rendu dit quelle passe du shader est en service :
			// DeferredShading = decal dans le G-buffer, Forward = fondu alpha.
			LosketBootstrap.Log("  camera=" + (Camera.main != null
				? Camera.main.actualRenderingPath.ToString() : "?") + " matte=" + matte);
			LosketBootstrap.Log("  affectedBy=" + affectedBy + " dose=" + dose.ToString("0") +
				" mag=" + BurnMag.ToString("0.00") +
				" peak=" + peakSkinTemp.ToString("0") + "K" +
				" dirStrength=" + (dose > 0f ? (dirAccum.magnitude / dose).ToString("0.00") : "n/a") +
				" fenetre=[" + patternWindowMin.ToString("0.0") + ", +" +
				patternWindowRange.ToString("0.0") + "]" +
				(HullKnown ? " coque=pointe " + hullTip.ToString("0.0") + " axe " +
					hullAxis.ToString("0.00") + " rayon " + hullRadius.ToString("0.00") : ""));
			if (exhaustModule != null) {
				LosketBootstrap.Log("  " + exhaustModule.Describe());
			}
			if (rig == null) {
				LosketBootstrap.Log("  (pas de rig)");
				return;
			}
			for (var i = 0; i < rig.Count; i++) {
				var r = rig.Overlays[i];
				if (r == null) {
					LosketBootstrap.Log("  overlay[" + i + "] DETRUIT");
					continue;
				}
				var m = rig.Materials[i];
				var srcName = r.transform.parent != null ? r.transform.parent.name : "?";
				var srcRenderer = r.transform.parent != null
					? r.transform.parent.GetComponent<Renderer>() : null;
				var srcShader = srcRenderer != null && srcRenderer.sharedMaterial != null &&
				                srcRenderer.sharedMaterial.shader != null
					? srcRenderer.sharedMaterial.shader.name : "?";
				LosketBootstrap.Log("  overlay[" + i + "] source='" + srcName +
					"' shaderBase='" + srcShader +
					"' overlay='" + (m.shader != null ? m.shader.name : "?") +
					"' useBaseAlpha=" + m.GetFloat("_UseBaseAlpha").ToString("0") +
					" visible=" + r.isVisible +
					" _BurnMag=" + m.GetFloat("_BurnMag").ToString("0.00"));
			}
		}

		/// <summary>Allume ou eteint l'apercu de la brulure. Il est commun a
		/// tout le vaisseau et s'ouvre avec sa fenetre de reglages (direction
		/// du vent, brulure, temperature) : voir LosketPreview.</summary>
		[KSPEvent(guiActiveEditor = true, guiName = "#LOC_Losket_PreviewShow",
			groupName = Group, groupDisplayName = GroupTitle)]
		public void ToggleEditorPreview()
		{
			LosketPreview.Toggle();
		}

		private void FixedUpdate()
		{
			if (!HighLogic.LoadedSceneIsFlight || vessel == null || part.packed) {
				return;
			}
			if (!BurnEnabled) {
				return;
			}

			// Suivi du pic de temperature de peau, meme hors accumulation de
			// suie : le bleu de chauffe peut apparaitre sans noircissement.
			var skin = (float)part.skinTemperature;
			if (skin > peakSkinTemp && TemperCanForm()) {
				peakSkinTemp = skin;
			}

			// A l'abri d'une coiffe ou d'une soute, pas de flux direct : pas de
			// suie. On s'appuie sur l'occlusion aerodynamique du jeu lui-meme.
			if (part.ShieldedFromAirstream) {
				return;
			}

			var rho = vessel.atmDensity;
			var v = vessel.srfSpeed;
			if (rho <= 0 || v < 200) {
				return;
			}

			var q = suttonGravesK * Math.Sqrt(rho) * v * v * v;
			var heating = q - fluxThreshold;
			if (heating <= 0) {
				return;
			}

			// Le reglage "Vitesse de brulure" multiplie la dose deposee, pas le
			// flux : le seuil d'accumulation reste physique, seule la vitesse
			// de noircissement change.
			var dq = (float)(heating * TimeWarp.fixedDeltaTime) * LosketSettings.BurnRate();

			// Le cote frappe par l'air est le cote prograde (surface).
			var flowWorld = ((Vector3)vessel.srf_velocity).normalized;
			var flowPart = part.transform.InverseTransformDirection(flowWorld);

			dirAccum += flowPart * dq;
			dose += dq;
			LosketEnvelope.Track(part, stowage, ref envState, ref envMin, ref envMax, ref envTick);

			if (++windowTick >= 30) {
				windowTick = 0;
				RecomputePatternWindow();
			}
		}

		/// <summary>
		/// Le revenu est un film d'oxyde : sur un vrai metal il ne se forme que
		/// la ou il y a de l'oxygene. Avec le reglage "oxygene requis", la piece
		/// ne retient sa temperature de pointe (d'ou vient la teinte) que
		/// lorsqu'elle chauffe dans une atmosphere qui en contient : une rentree
		/// sur Duna ou Eve noircit sans bleuir, une chauffe dans le vide ne
		/// laisse aucune teinte.
		/// La regle joue au moment de la chauffe, pas au rendu : ce qui a ete
		/// retenu sous oxygene reste, ou que le vaisseau aille ensuite.
		/// </summary>
		private bool TemperCanForm()
		{
			if (!LosketSettings.TemperNeedsOxygen()) {
				return true;
			}
			var body = vessel.mainBody;
			return body != null && body.atmosphere && body.atmosphereContainsOxygen &&
			       vessel.staticPressurekPa > 0.0;
		}

		private int windowTick;
		/// <summary>Editeur : 1 si la piece porte un module de deploiement
		/// (LosketStowage), 0 sinon, -1 tant que ce n'est pas regarde.</summary>
		private int previewDeployable = -1;

		/// <summary>
		/// Projette toutes les pieces du vaisseau sur l'axe du flux, dans
		/// l'espace motif de CETTE piece, et memorise les bornes. Appelee
		/// uniquement pendant l'accumulation : la fenetre est figee ensuite.
		/// </summary>
		private void RecomputePatternWindow()
		{
			EnsurePatternFrame();
			if (!patternFrameSet || dirAccum.sqrMagnitude < 1e-6f) {
				return;
			}

			var toPattern = PatternMatrix * part.transform.worldToLocalMatrix;
			var dirPattern = PatternMatrix.MultiplyVector(dirAccum.normalized).normalized;

			var lo = float.MaxValue;
			var hi = float.MinValue;
			var parts = vessel.parts;
			for (var i = 0; i < parts.Count; i++) {
				var other = parts[i];
				if (other == null) {
					continue;
				}
				var d = Vector3.Dot(
					toPattern.MultiplyPoint3x4(other.transform.position), dirPattern);
				if (d < lo) {
					lo = d;
				}
				if (d > hi) {
					hi = d;
				}
			}
			if (lo > hi) {
				return;
			}

			const float margin = 1.5f;
			patternWindowMin = lo - margin;
			patternWindowRange = hi - lo + 2f * margin;
		}

		private void LateUpdate()
		{
			// Piece "tuiles" de Procedural Tiled Heatshield : on passe apres
			// l'Update du mod pour couper sa brulure, ou la lui rendre si le
			// reglage vient d'etre decoche.
			if (tiledDecal != null) {
				LosketTiledShield.Drive(tiledDecal, tiledState, LosketTiledShield.Active);
			}

			if (HighLogic.LoadedSceneIsEditor) {
				UpdateShieldField();
				// Le bouton de chaque piece suit l'etat commun de l'apercu.
				if (previewLabelled != LosketPreview.Active) {
					previewLabelled = LosketPreview.Active;
					Events["ToggleEditorPreview"].guiName = Localizer.Format(previewLabelled
						? "#LOC_Losket_PreviewHide" : "#LOC_Losket_PreviewShow");
				}
				EditorPreviewUpdate();
				return;
			}
			if (!HighLogic.LoadedSceneIsFlight) {
				return;
			}

			TickCleanFade();
			var mag = BurnMag;
			burnDisplay = mag;
			UpdateCleanButton();

			// Reglage "tuiles de Procedural Tiled Heatshield" decoche : la
			// brulure de ces tuiles est rendue au mod, la notre ne s'y dessine
			// pas. Outil de developpement "limites des tuiles" : une piece au
			// motif Tuiles garde son rig meme propre, pour montrer ce que le
			// motif lit de sa texture.
			var limits = pattern > 1.5f && LosketDev.TileLimits;
			if (!BurnEnabled || (mag < 0.02f && !limits) || (DrivesTiles && !LosketTiledShield.Active)) {
				if (rig != null) {
					rig.Destroy();
					rig = null;
				}
				return;
			}

			if (shader == null) {
				return;
			}

			// Recensement : les coiffes procedurales (et tout maillage genere au
			// runtime) naissent et renaissent APRES notre scan initial. On
			// verifie periodiquement, en etale sur les pieces, que la geometrie
			// couverte est toujours la bonne, et on reconstruit sinon. Les
			// overlays partis sur des panneaux largues ne sont plus sous la
			// piece : ils survivent et emportent leurs marques.
			if (rig == null ||
			    ((Time.frameCount + (GetInstanceID() & 0xFF)) % 60 == 0 && RigIsStale())) {
				rig = NewRig(" (vol)");
			}

			// Direction moyenne du flux. Sa longueur relative mesure la
			// stabilite de la rentree : 1 = orientation constante, 0 = tumble.
			var dirStrength = dose > 0f ? dirAccum.magnitude / dose : 0f;
			var flowPart = dirAccum.sqrMagnitude > 1e-6f
				? dirAccum.normalized
				: Vector3.down;

			EnsurePatternFrame();

			var p = StyleParams();
			p.PartToPattern = PatternMatrix;
			if (patternWindowRange > 0f) {
				p.UsePatternWindow = true;
				p.PatternWindowMin = patternWindowMin;
				p.PatternWindowRange = patternWindowRange;
			}
			EnsureHull();
			p.Hull = new LosketHull {
				Known = HullKnown, Tip = hullTip, Axis = hullAxis, Radius = hullRadius,
			};
			p.WorldFlowDir = part.transform.TransformDirection(flowPart);
			p.BurnMag = mag;
			// Marques collees a la surface des maillages animes (portes de
			// soute, gouvernes, train) : calculees dans la pose du modele. Sauf
			// sur un deployable qui a brule deploye : sa pose du modele, repliee,
			// n'est pas celle ou il a recu son depot.
			p.FreezePose = stowage == null || envState == LosketEnvelope.Stowed;
			if (envState == LosketEnvelope.Stowed) {
				p.UseEnvelope = true;
				p.EnvelopeMin = envMin;
				p.EnvelopeMax = envMax;
			}
			// La teinte du revenu vient de la vraie temperature de pointe ;
			// l'irisation reglee par l'utilisateur ne joue que sur l'opacite.
			p.PeakTemp = Mathf.Clamp01((SmoothedPeakTemp() - temperMin) / (temperMax - temperMin));
			p.TemperGain = temperIntensity;
			// Reglage "oxygene requis", piece qui n'a rien retenu : pas de revenu
			// du tout, et un depot qui garde sa couleur jusqu'au bord.
			p.NoTemper = p.PeakTemp <= 0f && LosketSettings.TemperNeedsOxygen();
			p.TileDebug = limits;
			p.Wrap = Mathf.Lerp(2f, 1.3f, dirStrength);
			p.DirPower = Mathf.Lerp(0.5f, 1.5f, dirStrength);

			rig.Apply(p);
		}

		/// <summary>
		/// Temperature de pointe lissee avec les pieces attachees (40 % soi,
		/// 60 % moyenne du voisinage, soi compris). La simulation thermique de
		/// KSP donne des pics differents a des pieces voisines : sans lissage,
		/// la teinte du revenu fait des bandes nettes aux joints alors que le
		/// motif, lui, est continu. Rendu uniquement — l'etat persiste reste le
		/// pic reel de la piece.
		/// </summary>
		private float SmoothedPeakTemp()
		{
			if (Time.frameCount - neighboursFrame >= 60) {
				neighboursFrame = Time.frameCount;
				neighbours.Clear();
				if (part.parent != null) {
					var m = part.parent.FindModuleImplementing<ModuleLosketBurn>();
					if (m != null) {
						neighbours.Add(m);
					}
				}
				for (var i = 0; i < part.children.Count; i++) {
					var m = part.children[i].FindModuleImplementing<ModuleLosketBurn>();
					if (m != null) {
						neighbours.Add(m);
					}
				}
			}

			var sum = peakSkinTemp;
			var n = 1;
			for (var i = 0; i < neighbours.Count; i++) {
				var m = neighbours[i];
				if (m != null) {
					sum += m.peakSkinTemp;
					n++;
				}
			}
			return 0.4f * peakSkinTemp + 0.6f * (sum / n);
		}

		/// <summary>
		/// Apercu editeur : la piece telle qu'elle sortirait de la rentree reglee
		/// dans la fenetre d'apercu (LosketPreview), avec son style courant. Rien
		/// sur une piece que la brulure ne concerne pas ("Affecte par") : l'apercu
		/// montre ce que le vol donnerait. Ni sur des tuiles rendues a Procedural
		/// Tiled Heatshield (reglage decoche).
		/// Apercu eteint, une piece qui porte une brulure posee (BakePreview) la
		/// montre : c'est ce que le vaisseau aura sur le pas de tir.
		/// </summary>
		private void EditorPreviewUpdate()
		{
			var preview = LosketPreview.Active;
			var baked = !preview && bakedBurn && dose > 0f;
			// Outil de developpement "limites des tuiles" : le rig d'une piece
			// au motif Tuiles reste, sans depot, pour porter cette vue.
			var limits = pattern > 1.5f && LosketDev.TileLimits;
			if ((!preview && !baked && !limits) || shader == null || !BurnEnabled ||
			    (DrivesTiles && !LosketTiledShield.Active)) {
				if (rig != null) {
					rig.Destroy();
					rig = null;
				}
				return;
			}
			// Meme recensement qu'en vol : une coiffe redessinee dans l'editeur
			// regenere ses panneaux, l'apercu doit suivre.
			if (rig == null ||
			    ((Time.frameCount + (GetInstanceID() & 0xFF)) % 60 == 0 && RigIsStale())) {
				rig = NewRig(" (apercu)");
			}

			var p = StyleParams();
			// Repere du motif et fenetre du gradient : ceux du vaisseau entier,
			// comme en vol (EnsurePatternFrame, RecomputePatternWindow), pour que
			// le motif et le degrade passent d'une piece a l'autre. Rien n'est
			// enregistre : le vol capturera les siens.
			var root = LosketPreview.Root;
			if (root != null) {
				p.PartToPattern = Matrix4x4.TRS(
					root.InverseTransformPoint(part.transform.position),
					Quaternion.Inverse(root.rotation) * part.transform.rotation, Vector3.one);
				float min, range;
				if (baked) {
					// La fenetre relevee au moment de la pose.
					if (patternWindowRange > 0f) {
						p.UsePatternWindow = true;
						p.PatternWindowMin = patternWindowMin;
						p.PatternWindowRange = patternWindowRange;
					}
				} else if (preview && LosketPreview.PatternWindow(out min, out range)) {
					p.UsePatternWindow = true;
					p.PatternWindowMin = min;
					p.PatternWindowRange = range;
				}
				if (CarriesTiles) {
					p.Hull = LosketPreview.Hull();
				}
			}
			// Comme en vol : pose du modele pour les maillages animes, sauf sur
			// un deployable, que l'apercu montre tel qu'il est pose.
			if (previewDeployable < 0) {
				previewDeployable = LosketStowage.For(part) != null ? 1 : 0;
			}
			p.FreezePose = previewDeployable == 0;
			p.TemperGain = temperIntensity;
			// Les formules du vol, ou la stabilite se mesure sur la direction
			// accumulee.
			float stability;
			if (baked) {
				// L'etat pose sur la piece, lu comme le vol le lira.
				stability = Mathf.Clamp01(dirAccum.magnitude / dose);
				p.WorldFlowDir = part.transform.TransformDirection(
					dirAccum.sqrMagnitude > 1e-6f ? dirAccum.normalized : Vector3.down);
				p.BurnMag = BurnMag;
				p.PeakTemp = Mathf.Clamp01((peakSkinTemp - temperMin) / (temperMax - temperMin));
			} else {
				stability = LosketPreview.Stability;
				p.WorldFlowDir = LosketPreview.Direction(root != null ? root : part.transform);
				// Apercu eteint (vue "limites des tuiles" seule) : aucun depot.
				p.BurnMag = preview ? LosketPreview.Burn : 0f;
				p.PeakTemp = Mathf.Clamp01((LosketPreview.Temperature - temperMin) / (temperMax - temperMin));
			}
			p.TileDebug = limits;
			p.Wrap = Mathf.Lerp(2f, 1.3f, stability);
			p.DirPower = Mathf.Lerp(0.5f, 1.5f, stability);
			rig.Apply(p);
		}

		/// <summary>
		/// Outil de developpement : pose sur la piece la brulure que montre
		/// l'apercu de l'editeur, dans les champs memes que le vol remplit (dose,
		/// direction, temperature de pointe, fenetre du gradient). Enregistree
		/// avec le vaisseau, elle est gardee au pas de tir (bakedBurn) : le
		/// vaisseau decolle deja brule, tel que l'apercu le montrait. La graine
		/// du motif Tuiles n'est pas touchee, pour les memes tirages qu'a l'ecran.
		/// Une piece que la brulure ne concerne pas reste propre. Vrai si la
		/// piece porte une brulure posee a la sortie.
		/// </summary>
		public bool BakePreview()
		{
			ClearBake();
			var root = LosketPreview.Root;
			var burn = Mathf.Clamp(LosketPreview.Burn, 0f, 0.999f);
			if (root == null || !BurnEnabled || burn < 0.02f) {
				return false;
			}
			dose = -doseScale * Mathf.Log(1f - burn);
			// Longueur relative de la direction accumulee = stabilite de la
			// rentree, comme la mesure le rendu en vol.
			dirAccum = part.transform.InverseTransformDirection(LosketPreview.Direction(root)) *
			           (dose * Mathf.Clamp01(LosketPreview.Stability));
			peakSkinTemp = LosketPreview.Temperature;
			// Reperes d'un vol precedent (vaisseau enregistre en vol) : a
			// reprendre sur le pas de tir, comme pour une piece neuve.
			patternFrameSet = false;
			hullRadius = -1f;
			envState = LosketEnvelope.None;
			patternWindowMin = 0f;
			patternWindowRange = -1f;
			float min, range;
			if (LosketPreview.PatternWindow(out min, out range)) {
				patternWindowMin = min;
				patternWindowRange = range;
			}
			bakedBurn = true;
			return true;
		}

		/// <summary>Retire la brulure posee par BakePreview, s'il y en a une.
		/// Vrai dans ce cas.</summary>
		public bool ClearBake()
		{
			if (!bakedBurn) {
				return false;
			}
			dose = 0f;
			peakSkinTemp = 0f;
			dirAccum = Vector3.zero;
			patternWindowMin = 0f;
			patternWindowRange = -1f;
			// Le repere du motif et celui de la coque sont a capturer en vol.
			patternFrameSet = false;
			hullRadius = -1f;
			envState = LosketEnvelope.None;
			bakedBurn = false;
			return true;
		}

		// --- Rig de la piece, ou de ses tuiles ---
		// Une piece "tuiles" de Procedural Tiled Heatshield ne porte pas de
		// maillage a elle : son rig couvre les maillages de tuiles qu'elle a
		// poses, ou que le mod les ait accroches (LosketOverlayRig.CreateForTiles).

		private static readonly System.Collections.Generic.List<Renderer> tileScratch =
			new System.Collections.Generic.List<Renderer>();

		private bool DrivesTiles
		{
			get { return tiledDecal != null && LosketTiledShield.DecalDriven; }
		}

		private bool RigIsStale()
		{
			if (!DrivesTiles) {
				return rig.IsStale(part);
			}
			LosketTiledShield.CollectTiles(tiledDecal, tileScratch);
			return rig.IsStale(tileScratch);
		}

		private LosketOverlayRig NewRig(string suffix)
		{
			var id = part.partInfo.name + "#" + GetInstanceID() + suffix;
			if (!DrivesTiles) {
				return LosketOverlayRig.Create(part, shader, id);
			}
			LosketTiledShield.CollectTiles(tiledDecal, tileScratch);
			return LosketOverlayRig.CreateForTiles(part, tileScratch, shader, id);
		}

		/// <summary>Parametres visuels issus du style persistant de la piece.</summary>
		internal BurnParams StyleParams()
		{
			var p = BurnParams.Defaults();
			p.Sharpness = sharpness;
			p.Streak = streak;
			p.NoiseScale = noiseScale;
			p.Pattern = pattern;
			p.Bleach = bleach;
			p.DepositColor = new Color(sootR, sootG, sootB);
			p.Matte = matte ? 1f : 0f;
			p.TileSize = tileSize;
			p.TileLeak = tileLeak;
			p.TileBroken = tileBroken;
			p.TileLength = tileLength;
			p.TileFan = tileFan;
			p.TileEdgeWear = tileEdgeWear;
			p.TileStyle = tileStyle;
			p.TileSeed = tileSeed;
			p.MetalParts = tileMetalParts;
			return p;
		}

		private void OnDestroy()
		{
			LosketUserPresets.Changed -= RefreshPresetChoices;
			GameEvents.onEditorVariantApplied.Remove(OnVariantApplied);
			LosketStyleWindow.CloseIfTarget(this);
			if (rig != null) {
				rig.Destroy();
				rig = null;
			}
		}
	}
}
