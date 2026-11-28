using System;
using System.Reflection;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Bouton Losket dans la barre d'applications (centre spatial, editeur,
	/// vol) : le point d'entree decouvrable vers les reglages du mod. Les
	/// options de difficulte restent le lieu de stockage, mais personne ne
	/// pense a aller les y chercher.
	///
	/// Si Toolbar Controller est installe, le bouton passe par lui : le joueur
	/// choisit alors dans les reglages de ce mod la barre qui le porte (stock,
	/// Blizzy, les deux, aucune), comme pour ses autres mods. Sinon le bouton
	/// est pose directement dans la barre stock. Toolbar Controller reste
	/// facultatif : il est appele par reflexion, sans reference a sa DLL -
	/// une reference directe empecherait Losket de se charger sans lui.
	/// </summary>
	[KSPAddon(KSPAddon.Startup.MainMenu, true)]
	public class LosketAppButton : MonoBehaviour
	{
		/// <summary>Icones, chemins relatifs a GameData et sans extension : 38
		/// pixels pour la barre stock, 24 pour la barre de Blizzy.</summary>
		private const string LargeIcon = "Losket/Textures/toolbar";
		private const string SmallIcon = "Losket/Textures/toolbar_24";

		/// <summary>Identifiant du bouton chez Toolbar Controller et Blizzy.</summary>
		private const string ToolbarId = "LosketSettings";

		private const ApplicationLauncher.AppScenes Scenes =
			ApplicationLauncher.AppScenes.SPACECENTER |
			ApplicationLauncher.AppScenes.FLIGHT |
			ApplicationLauncher.AppScenes.VAB |
			ApplicationLauncher.AppScenes.SPH;

		private static ApplicationLauncherButton button;

		/// <summary>Type ToolbarControl_NS.ToolbarControl, null si le mod est
		/// absent ou si son interface n'est pas celle attendue.</summary>
		private static Type toolbarType;
		/// <summary>Le composant ToolbarControl qui porte notre bouton.</summary>
		private Component toolbarControl;

		private void Awake()
		{
			DontDestroyOnLoad(gameObject);
			toolbarType = RegisterWithToolbarControl();
			GameEvents.onGUIApplicationLauncherReady.Add(OnLauncherReady);
			GameEvents.onGUIApplicationLauncherDestroyed.Add(OnLauncherDestroyed);
			GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneReady);
		}

		/// <summary>
		/// Declare Losket a Toolbar Controller, ce qui l'inscrit sur sa page de
		/// reglages. A faire au menu principal au plus tard : c'est la que ce
		/// mod fige la liste des boutons qu'il gere. Rend son type, ou null
		/// s'il n'est pas installe.
		/// </summary>
		private static Type RegisterWithToolbarControl()
		{
			Type type = null;
			foreach (var loaded in AssemblyLoader.loadedAssemblies) {
				if (loaded.assembly != null) {
					type = loaded.assembly.GetType("ToolbarControl_NS.ToolbarControl", false);
					if (type != null) {
						break;
					}
				}
			}
			if (type == null) {
				return null;
			}

			try {
				var register = type.GetMethod("RegisterMod", BindingFlags.Public | BindingFlags.Static,
					null, new[] { typeof(string), typeof(string), typeof(bool), typeof(bool), typeof(bool) },
					null);
				if (register == null) {
					throw new MissingMethodException("ToolbarControl.RegisterMod");
				}
				// Barre stock par defaut, Blizzy au choix du joueur ; "aucune
				// barre" autorise : les reglages restent dans les options de
				// difficulte.
				register.Invoke(null, new object[] {
					LosketBootstrap.ModName, LosketBootstrap.ModName, false, true, true });
				LosketBootstrap.Log("Toolbar Controller present : le bouton passe par lui");
				return type;
			} catch (Exception e) {
				LosketBootstrap.LogWarning("Toolbar Controller present mais inutilisable (" +
					Describe(e) + ") - bouton pose dans la barre stock");
				return null;
			}
		}

		private void OnLauncherReady()
		{
			AddButton();
		}

		private void OnSceneReady(GameScenes scene)
		{
			AddButton();
		}

		private void AddButton()
		{
			if (toolbarType != null) {
				// Hors partie (menu principal), Toolbar Controller ne peut pas
				// lire ses propres reglages : on attend la premiere scene de jeu.
				if (toolbarControl != null || HighLogic.CurrentGame == null) {
					return;
				}
				if (AddManagedButton()) {
					return;
				}
			}

			if (button != null || !ApplicationLauncher.Ready) {
				return;
			}

			var icon = GameDatabase.Instance.GetTexture(LargeIcon, false);
			if (icon == null) {
				LosketBootstrap.LogWarning(
					"icone de barre d'applications introuvable " +
					"- GameData/Losket/Textures/toolbar.png manque a l'installation");
				return;
			}

			button = ApplicationLauncher.Instance.AddModApplication(
				LosketSettingsWindow.Toggle, LosketSettingsWindow.Toggle,
				null, null, null, null, Scenes, icon);
		}

		/// <summary>
		/// Pose le bouton par Toolbar Controller : un composant ToolbarControl
		/// sur cet objet, qui cree et retire lui-meme le bouton stock et celui
		/// de Blizzy selon le choix du joueur. Faux si son interface n'est pas
		/// celle attendue - on se rabat alors sur la barre stock pour de bon.
		/// </summary>
		private bool AddManagedButton()
		{
			Component control = null;
			try {
				var handlerType = toolbarType.GetNestedType("TC_ClickHandler");
				var add = handlerType == null ? null : toolbarType.GetMethod("AddToAllToolbars", new[] {
					handlerType, handlerType, typeof(ApplicationLauncher.AppScenes),
					typeof(string), typeof(string), typeof(string), typeof(string), typeof(string) });
				if (add == null) {
					throw new MissingMethodException("ToolbarControl.AddToAllToolbars");
				}
				var toggle = Delegate.CreateDelegate(handlerType,
					typeof(LosketSettingsWindow).GetMethod("Toggle", BindingFlags.Public | BindingFlags.Static));

				control = gameObject.AddComponent(toolbarType);
				add.Invoke(control, new object[] {
					toggle, toggle, Scenes, LosketBootstrap.ModName, ToolbarId,
					LargeIcon, SmallIcon, Localizer.Format("#LOC_Losket_Group") });
				toolbarControl = control;
				return true;
			} catch (Exception e) {
				LosketBootstrap.LogWarning("Toolbar Controller a refuse le bouton (" +
					Describe(e) + ") - bouton pose dans la barre stock");
				if (control != null) {
					Destroy(control);
				}
				toolbarType = null;
				return false;
			}
		}

		private void OnLauncherDestroyed()
		{
			// Retour au menu principal : la barre est detruite. Toolbar
			// Controller retire alors son bouton et cesse d'ecouter la barre ;
			// son composant ne le reposerait pas a la partie suivante. On le
			// detruit, AddButton en recreera un.
			if (toolbarControl != null) {
				Destroy(toolbarControl);
				toolbarControl = null;
			}
			if (button != null) {
				ApplicationLauncher.Instance.RemoveModApplication(button);
				button = null;
			}
		}

		/// <summary>Message de l'exception d'origine : la reflexion emballe
		/// celle de la methode appelee dans une TargetInvocationException.</summary>
		private static string Describe(Exception e)
		{
			var inner = e is TargetInvocationException && e.InnerException != null
				? e.InnerException : e;
			return inner.GetType().Name + " : " + inner.Message;
		}
	}
}
