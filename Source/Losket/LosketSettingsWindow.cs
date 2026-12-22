using KSP.Localization;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Fenetre des reglages globaux, ouverte par le bouton de la barre
	/// d'applications. Edite directement les parametres de partie
	/// (LosketSettings) : memes valeurs que l'onglet Losket des options de
	/// difficulte, juste accessibles sans les chercher.
	/// </summary>
	public class LosketSettingsWindow : MonoBehaviour
	{
		private const string LockId = "LosketSettingsWindow";

		private static LosketSettingsWindow instance;

		private bool visible;
		private Rect windowRect = new Rect(200f, 120f, 340f, 0f);
		private bool inputLocked;

		// Preregle des nouvelles pieces : un bouton qui deroule la liste des
		// preregles. La liste affichee est figee a la passe Layout (un clic la
		// change en cours de passe, IMGUI y perdrait le compte de ses
		// controles).
		private bool choosingPreset;
		private bool showPresetChoices;
		private bool showDevTools;
		private string[] presetKeys = new string[0];
		private string[] presetLabels = new string[0];

		public static void Toggle()
		{
			if (instance == null) {
				var go = new GameObject("LosketSettingsWindow");
				DontDestroyOnLoad(go);
				instance = go.AddComponent<LosketSettingsWindow>();
			}
			instance.visible = !instance.visible;
			if (!instance.visible) {
				instance.ReleaseLock();
			}
		}

		private void OnGUI()
		{
			if (!visible) {
				return;
			}

			GUI.skin = HighLogic.Skin;
			windowRect = GUILayout.Window(GetInstanceID(), windowRect, DrawWindow,
				Localizer.Format("#LOC_Losket_Group"));

			// Bloque les clics de l'editeur sous la fenetre.
			if (HighLogic.LoadedSceneIsEditor) {
				var hover = windowRect.Contains(new Vector2(Input.mousePosition.x,
					Screen.height - Input.mousePosition.y));
				if (hover && !inputLocked) {
					InputLockManager.SetControlLock(ControlTypes.EDITOR_UI, LockId);
					inputLocked = true;
				} else if (!hover && inputLocked) {
					ReleaseLock();
				}
			}
		}

		private void DrawWindow(int id)
		{
			// Dans l'editeur, l'acces au preregle de tout le vaisseau passe
			// avant les defauts de partie : c'est ce qu'on vient y chercher.
			if (HighLogic.LoadedSceneIsEditor) {
				if (GUILayout.Button(Localizer.Format("#LOC_Losket_Vessel_Open"))) {
					LosketVesselWindow.Toggle();
				}
				GUILayout.Space(6f);
			}

			var settings = LosketSettings.Instance;
			if (settings == null) {
				GUILayout.Label(Localizer.Format("#LOC_Losket_Set_NoGame"));
			} else {
				settings.burnByDefault = GUILayout.Toggle(settings.burnByDefault,
					Localizer.Format("#LOC_Losket_Set_Burn"));
				settings.burnRate = RateSlider("#LOC_Losket_Set_BurnRate", settings.burnRate);
				DefaultPresetRow(settings);
				settings.temperNeedsOxygen = GUILayout.Toggle(settings.temperNeedsOxygen,
					Localizer.Format("#LOC_Losket_Set_TemperOxygen"));
				GUILayout.Space(6f);
				settings.dustByDefault = GUILayout.Toggle(settings.dustByDefault,
					Localizer.Format("#LOC_Losket_Set_Dust"));
				settings.dustRate = RateSlider("#LOC_Losket_Set_DustRate", settings.dustRate);
				settings.dustInVacuum = GUILayout.Toggle(settings.dustInVacuum,
					Localizer.Format("#LOC_Losket_Set_DustVacuum"));
				settings.dustBodyColors = GUILayout.Toggle(settings.dustBodyColors,
					Localizer.Format("#LOC_Losket_Set_DustBodyColor"));
				// Curseur lineaire par pas de 5 % : 0 % = les panneaux ignorent
				// la poussiere.
				GUILayout.Label(Localizer.Format("#LOC_Losket_Set_SolarLoss") +
				                " : " + settings.solarDustLoss.ToString("P0"));
				var loss = GUILayout.HorizontalSlider(settings.solarDustLoss, 0f, 1f);
				settings.solarDustLoss = Mathf.Round(loss * 20f) / 20f;
				GUILayout.Space(6f);
				settings.exhaustMarks = GUILayout.Toggle(settings.exhaustMarks,
					Localizer.Format("#LOC_Losket_Set_Exhaust"));
				settings.exhaustRate = RateSlider("#LOC_Losket_Set_ExhaustRate",
					settings.exhaustRate);
				GUILayout.Space(6f);
				// Seulement si Procedural Tiled Heatshield est installe.
				if (LosketTiledShield.Installed) {
					settings.tiledShield = GUILayout.Toggle(settings.tiledShield,
						Localizer.Format("#LOC_Losket_Set_TiledShield"));
					GUILayout.Space(6f);
				}
				settings.interfaceDev = GUILayout.Toggle(settings.interfaceDev,
					Localizer.Format("#LOC_Losket_Set_DevUI"));
				// Les outils de developpement (pipette du sol, boites des pieces
				// deployables, limites des tuiles) ont leur fenetre. Bouton fige
				// a la passe Layout : la case juste au-dessus le fait apparaitre
				// en cours de passe.
				if (Event.current.type == EventType.Layout) {
					showDevTools = settings.interfaceDev;
				}
				if (showDevTools && GUILayout.Button(Localizer.Format("#LOC_Losket_Dev_Open"))) {
					LosketDevWindow.Toggle();
				}
				GUILayout.Space(6f);
				GUILayout.Label(Localizer.Format("#LOC_Losket_Set_Note"));
			}

			GUILayout.Space(8f);
			if (GUILayout.Button(Localizer.Format("#LOC_Losket_Win_Close"))) {
				visible = false;
				ReleaseLock();
			}

			GUI.DragWindow();
		}

		/// <summary>
		/// Preregle donne aux pieces nouvellement posees, a la place de Suie :
		/// le bouton porte le preregle courant et deroule la liste (ceux du
		/// mod, puis ceux du joueur) ; en choisir un la referme.
		/// </summary>
		private void DefaultPresetRow(LosketSettings settings)
		{
			if (Event.current.type == EventType.Layout) {
				showPresetChoices = choosingPreset;
				if (showPresetChoices) {
					presetKeys = LosketKeys.DefaultPresetOptions();
					presetLabels = new string[presetKeys.Length];
					for (var i = 0; i < presetKeys.Length; i++) {
						presetLabels[i] = LosketKeys.PresetLabel(presetKeys[i]);
					}
				}
			}
			var current = LosketSettings.DefaultPresetKey();
			GUILayout.BeginHorizontal();
			GUILayout.Label(Localizer.Format("#LOC_Losket_Set_DefaultPreset"));
			if (GUILayout.Button(LosketKeys.PresetLabel(current), GUILayout.Width(130f))) {
				choosingPreset = !choosingPreset;
			}
			GUILayout.EndHorizontal();
			if (!showPresetChoices) {
				return;
			}
			var selected = System.Array.IndexOf(presetKeys, current);
			var chosen = GUILayout.SelectionGrid(selected, presetLabels, 2);
			if (chosen != selected && chosen >= 0) {
				settings.defaultPreset = presetKeys[chosen];
				choosingPreset = false;
			}
		}

		/// <summary>Curseur de vitesse logarithmique : x0.1 a gauche, x1 au
		/// centre, x10 a droite, par pas de 10 %.</summary>
		private static float RateSlider(string labelTag, float rate)
		{
			GUILayout.Label(Localizer.Format(labelTag) + " : x" + rate.ToString("0.##"));
			var current = Mathf.Log10(rate);
			var log = GUILayout.HorizontalSlider(current, -1f, 1f);
			// Curseur non touche : la valeur reste telle quelle. L'arrondir a
			// chaque affichage deplacait un reglage fait dans le menu de
			// difficulte (autre pas) des l'ouverture de la fenetre.
			if (Mathf.Approximately(log, current)) {
				return rate;
			}
			return Mathf.Pow(10f, Mathf.Round(log * 24f) / 24f);
		}

		private void ReleaseLock()
		{
			if (inputLocked) {
				InputLockManager.RemoveControlLock(LockId);
				inputLocked = false;
			}
		}

		private void OnDestroy()
		{
			ReleaseLock();
			if (instance == this) {
				instance = null;
			}
		}
	}
}
