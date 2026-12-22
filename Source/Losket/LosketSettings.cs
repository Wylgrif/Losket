using KSP.Localization;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Reglages globaux du mod, integres au menu Difficulte du jeu
	/// (Parametres > Losket). Remplace le config.cfg envisage au depart :
	/// persistance par sauvegarde et interface stock gratuites.
	///
	/// Deux booleens plutot qu'une enumeration a quatre valeurs : KSP affiche
	/// les enumerations par le nom brut de leurs membres, qui ne passe pas par
	/// Localizer. Les booleens sont rendus en cases a cocher dont le libelle,
	/// lui, est bien localise.
	/// </summary>
	public class LosketSettings : GameParameters.CustomParameterNode
	{
		public override string Title { get { return Localizer.Format("#LOC_Losket_Group"); } }
		public override string Section { get { return "Losket"; } }
		public override string DisplaySection { get { return Localizer.Format("#LOC_Losket_Group"); } }
		public override int SectionOrder { get { return 1; } }
		public override GameParameters.GameMode GameMode { get { return GameParameters.GameMode.ANY; } }
		/// <summary>Seule la perte solaire suit les prereglages de difficulte :
		/// c'est le seul reglage qui touche au jeu et pas seulement au visuel.</summary>
		public override bool HasPresets { get { return true; } }

		public override void SetDifficultyPreset(GameParameters.Preset preset)
		{
			switch (preset) {
				case GameParameters.Preset.Easy:
					solarDustLoss = 0f;
					break;
				case GameParameters.Preset.Normal:
					solarDustLoss = 0.5f;
					break;
				case GameParameters.Preset.Moderate:
					solarDustLoss = 0.7f;
					break;
				case GameParameters.Preset.Hard:
					solarDustLoss = 1f;
					break;
			}
		}

		[GameParameters.CustomParameterUI("#LOC_Losket_Set_Burn",
			toolTip = "#LOC_Losket_Set_BurnTip")]
		public bool burnByDefault = true;

		/// <summary>Cle du preregle de brulure donne aux pieces nouvellement
		/// posees dans l'editeur (LosketKeys.Preset*, ou "User:nom" pour un
		/// preregle du joueur), a la place de Suie. Sans attribut d'interface :
		/// KSP l'enregistre tel quel, et c'est DefaultPresetChoice qui le montre.</summary>
		public string defaultPreset = LosketKeys.PresetSoot;

		/// <summary>
		/// Le meme reglage, tel que le menu de difficulte l'affiche : par son
		/// libelle traduit. KSP montre la valeur brute d'un choix dans une
		/// liste ; avec la cle, on lirait "SootGrey" ou "User:Mon reglage".
		/// Non enregistre (autoPersistance) : seule la cle l'est.
		/// </summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_DefaultPreset",
			toolTip = "#LOC_Losket_Set_DefaultPresetTip", autoPersistance = false)]
		public string DefaultPresetChoice
		{
			get { return LosketKeys.PresetLabel(ValidPreset(defaultPreset)); }
			set
			{
				foreach (var key in LosketKeys.DefaultPresetOptions()) {
					if (LosketKeys.PresetLabel(key) == value) {
						defaultPreset = key;
						return;
					}
				}
			}
		}

		/// <summary>Libelles proposes par le menu de difficulte pour
		/// DefaultPresetChoice ; null pour les autres reglages (KSP garde
		/// alors leur controle ordinaire).</summary>
		public override System.Collections.IList ValidValues(System.Reflection.MemberInfo member)
		{
			if (member.Name != "DefaultPresetChoice") {
				return null;
			}
			var labels = new System.Collections.Generic.List<string>();
			foreach (var key in LosketKeys.DefaultPresetOptions()) {
				labels.Add(LosketKeys.PresetLabel(key));
			}
			return labels;
		}

		/// <summary>La cle si elle designe encore un preregle (un preregle du
		/// joueur peut avoir ete supprime depuis), Suie sinon.</summary>
		private static string ValidPreset(string key)
		{
			if (System.Array.IndexOf(LosketKeys.BuiltInPresets, key) >= 0) {
				return key;
			}
			return LosketKeys.IsUserPreset(key) &&
			       LosketUserPresets.Find(LosketKeys.UserPresetName(key)) != null
				? key : LosketKeys.PresetSoot;
		}

		/// <summary>Preregle des pieces nouvellement posees, Suie sans partie
		/// chargee.</summary>
		public static string DefaultPresetKey()
		{
			var s = Instance;
			return s != null ? ValidPreset(s.defaultPreset) : LosketKeys.PresetSoot;
		}

		/// <summary>Multiplicateur de la vitesse de brulure a la rentree.
		/// Meme echelle logarithmique que les deux autres : x0.1 a x10.</summary>
		[GameParameters.CustomFloatParameterUI("#LOC_Losket_Set_BurnRate",
			toolTip = "#LOC_Losket_Set_BurnRateTip", minValue = 0.1f, maxValue = 10f,
			logBase = 10f, stepCount = 21, displayFormat = "F2")]
		public float burnRate = 1f;

		/// <summary>Le revenu (bleu de chauffe) est un film d'oxyde : coche, il
		/// ne se forme que lorsque la piece chauffe dans une atmosphere qui
		/// contient de l'oxygene (Kerbin, Laythe). Decoche (defaut), il suit la
		/// temperature partout, comme avant. Voir ModuleLosketBurn.TemperCanForm.</summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_TemperOxygen",
			toolTip = "#LOC_Losket_Set_TemperOxygenTip")]
		public bool temperNeedsOxygen = false;

		[GameParameters.CustomParameterUI("#LOC_Losket_Set_Dust",
			toolTip = "#LOC_Losket_Set_DustTip")]
		public bool dustByDefault = true;

		/// <summary>Multiplicateur de la vitesse de depot de la poussiere.
		/// Echelle logarithmique : x0.1 a x10, x1 au centre.</summary>
		[GameParameters.CustomFloatParameterUI("#LOC_Losket_Set_DustRate",
			toolTip = "#LOC_Losket_Set_DustRateTip", minValue = 0.1f, maxValue = 10f,
			logBase = 10f, stepCount = 21, displayFormat = "F2")]
		public float dustRate = 1f;

		/// <summary>Poussiere soulevee aussi dans le vide (Mun, Minmus...).
		/// Decoche, le seuil de pression de Configs/losket-settings.cfg
		/// s'applique.</summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_DustVacuum",
			toolTip = "#LOC_Losket_Set_DustVacuumTip")]
		public bool dustInVacuum = false;

		/// <summary>Couleur de la poussiere lue dans Configs/dust-colors.cfg
		/// par astre. Decoche, le gris-brun par defaut partout : c'est la
		/// teinte du nuage 3D de Volumetric Ground FX, pour que depot et
		/// nuage soient assortis.</summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_DustBodyColor",
			toolTip = "#LOC_Losket_Set_DustBodyColorTip")]
		public bool dustBodyColors = true;

		/// <summary>Part de la puissance d'un panneau solaire perdue sous une
		/// couche de poussiere complete, proportionnelle au recouvrement. 0 =
		/// la poussiere n'a aucun effet sur les panneaux. Suit le prereglage de
		/// difficulte (facile 0 %, normal 50 %, modere 70 %, difficile 100 %).
		/// Pas d'asPercentage : le menu de difficulte arrondit la valeur
		/// brute (0..1) avec displayFormat, et "F0" la ramenait a 0 ou 1. Avec
		/// "P0" il arrondit sur les pourcents et affiche lui-meme "50 %".</summary>
		[GameParameters.CustomFloatParameterUI("#LOC_Losket_Set_SolarLoss",
			toolTip = "#LOC_Losket_Set_SolarLossTip", minValue = 0f, maxValue = 1f,
			stepCount = 21, displayFormat = "P0")]
		public float solarDustLoss = 0.5f;

		/// <summary>Marques laissees par les panaches de moteurs. S'applique
		/// aux pieces dont "Affecte par" comprend la brulure.</summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_Exhaust",
			toolTip = "#LOC_Losket_Set_ExhaustTip")]
		public bool exhaustMarks = true;

		/// <summary>Multiplicateur de la vitesse de marquage par les panaches.</summary>
		[GameParameters.CustomFloatParameterUI("#LOC_Losket_Set_ExhaustRate",
			toolTip = "#LOC_Losket_Set_ExhaustRateTip", minValue = 0.1f, maxValue = 10f,
			logBase = 10f, stepCount = 21, displayFormat = "F2")]
		public float exhaustRate = 1f;

		/// <summary>Tuiles de Procedural Tiled Heatshield : Losket remplace la
		/// brulure de ce mod par la sienne (voir LosketTiledShield). La case
		/// n'existe que si le mod est installe (Enabled).</summary>
		[GameParameters.CustomParameterUI("#LOC_Losket_Set_TiledShield",
			toolTip = "#LOC_Losket_Set_TiledShieldTip")]
		public bool tiledShield = true;

		[GameParameters.CustomParameterUI("#LOC_Losket_Set_DevUI",
			toolTip = "#LOC_Losket_Set_DevUITip")]
		public bool interfaceDev = false;

		/// <summary>Un reglage qui ne concerne qu'un mod absent n'est pas
		/// affiche du tout.</summary>
		public override bool Enabled(System.Reflection.MemberInfo member, GameParameters parameters)
		{
			return member.Name != "tiledShield" || LosketTiledShield.Installed;
		}

		/// <summary>Vrai si Losket marque les tuiles de Procedural Tiled
		/// Heatshield a la place de ce mod. Coche sans partie chargee.</summary>
		public static bool TiledShield()
		{
			var s = Instance;
			return s == null || s.tiledShield;
		}

		/// <summary>Facteur de brulure a la rentree, 1 sans partie chargee.</summary>
		public static float BurnRate()
		{
			var s = Instance;
			return s != null ? Mathf.Clamp(s.burnRate, 0.1f, 10f) : 1f;
		}

		/// <summary>Vrai si le revenu ne se forme que sous une atmosphere qui
		/// contient de l'oxygene. Faux sans partie chargee.</summary>
		public static bool TemperNeedsOxygen()
		{
			var s = Instance;
			return s != null && s.temperNeedsOxygen;
		}

		/// <summary>Vrai si les outils de developpement sont demandes (case
		/// "Curseurs de developpement"). Faux sans partie chargee.</summary>
		public static bool DevUI()
		{
			var s = Instance;
			return s != null && s.interfaceDev;
		}

		/// <summary>Facteur de depot de la poussiere, 1 sans partie chargee.</summary>
		public static float DustRate()
		{
			var s = Instance;
			return s != null ? Mathf.Clamp(s.dustRate, 0.1f, 10f) : 1f;
		}

		/// <summary>Pression (atm) sous laquelle les moteurs ne soulevent pas
		/// de poussiere : 0 si la case "dans le vide" est cochee, sinon le
		/// seuil du cfg.</summary>
		public static float DustMinPressureAtm()
		{
			var s = Instance;
			return s != null && s.dustInVacuum ? 0f : LosketBootstrap.DustMinPressureAtm;
		}

		/// <summary>Vrai si la poussiere prend la couleur de l'astre (table de
		/// dust-colors.cfg, ou sol echantillonne pour un astre qui n'y est
		/// pas), faux pour le gris-brun par defaut partout.</summary>
		public static bool DustBodyColors()
		{
			var s = Instance;
			return s == null || s.dustBodyColors;
		}

		/// <summary>Perte de puissance solaire a recouvrement complet, 0 sans
		/// partie chargee.</summary>
		public static float SolarDustLoss()
		{
			var s = Instance;
			return s != null ? Mathf.Clamp01(s.solarDustLoss) : 0f;
		}

		/// <summary>Vrai si les panaches de moteurs marquent les pieces.</summary>
		public static bool ExhaustMarks()
		{
			var s = Instance;
			return s == null || s.exhaustMarks;
		}

		/// <summary>Facteur de marquage des panaches, 1 sans partie chargee.</summary>
		public static float ExhaustRate()
		{
			var s = Instance;
			return s != null ? Mathf.Clamp(s.exhaustRate, 0.1f, 10f) : 1f;
		}

		/// <summary>Raccourci d'acces, null hors partie chargee.</summary>
		public static LosketSettings Instance
		{
			get
			{
				return HighLogic.CurrentGame != null
					? HighLogic.CurrentGame.Parameters.CustomParams<LosketSettings>()
					: null;
			}
		}

		/// <summary>Cle "Affecte par" correspondant au defaut global.</summary>
		public static string DefaultAffectedKey()
		{
			var s = Instance;
			var burn = s == null || s.burnByDefault;
			var dust = s == null || s.dustByDefault;

			if (burn && dust) {
				return LosketKeys.AffectedBoth;
			}
			if (burn) {
				return LosketKeys.AffectedBurn;
			}
			return dust ? LosketKeys.AffectedDust : LosketKeys.AffectedNone;
		}
	}

	/// <summary>
	/// Donne le preregle par defaut aux pieces que le joueur sort de la liste
	/// de l'editeur. KSP signale ces pieces par PartCreated ; le meme signal
	/// part aussi quand un sous-assemblage est pose, d'ou le tri fait par
	/// ModuleLosketBurn.ApplyDefaultPreset (une piece chargee depuis un
	/// fichier garde son preregle). Les copies (alt+clic, symetrie) heritent
	/// de leur modele sans passer ici.
	/// </summary>
	[KSPAddon(KSPAddon.Startup.EditorAny, false)]
	public class LosketEditorDefaults : MonoBehaviour
	{
		private void Start()
		{
			GameEvents.onEditorPartEvent.Add(OnPartEvent);
		}

		private void OnDestroy()
		{
			GameEvents.onEditorPartEvent.Remove(OnPartEvent);
		}

		private void OnPartEvent(ConstructionEventType type, Part part)
		{
			if (type != ConstructionEventType.PartCreated || part == null) {
				return;
			}
			var burn = part.FindModuleImplementing<ModuleLosketBurn>();
			if (burn != null) {
				burn.ApplyDefaultPreset();
			}
		}
	}
}
