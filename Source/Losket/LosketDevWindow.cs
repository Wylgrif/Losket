using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Losket
{
	/// <summary>
	/// Etat des outils de developpement, communs a toute la partie. Ils ne
	/// valent que tant que la case "Curseurs de developpement" des reglages est
	/// cochee : la decocher les eteint tous d'un coup, sans les oublier.
	/// Rien n'est enregistre : ce sont des vues, pas des reglages.
	/// </summary>
	public static class LosketDev
	{
		private static bool boxes;
		private static bool tileLimits;

		/// <summary>Boites des pieces deployables dessinees (LosketDevBoxes).</summary>
		public static bool Boxes
		{
			get { return boxes && LosketSettings.DevUI(); }
			set
			{
				boxes = value;
				if (value) {
					LosketDevBoxes.Ensure();
				}
			}
		}

		/// <summary>Vue "limites des tuiles" : les pieces au motif Tuiles
		/// montrent ce que le motif a lu de leur texture, a la place du depot
		/// (ModuleLosketBurn, _TileDebug dans le shader).</summary>
		public static bool TileLimits
		{
			get { return tileLimits && LosketSettings.DevUI(); }
			set { tileLimits = value; }
		}

		// Couleurs des boites, reprises par la legende de la fenetre.
		public static readonly Color BoxBurn = new Color(1f, 0.55f, 0.1f);
		public static readonly Color BoxDust = new Color(1f, 0.9f, 0.3f);
		public static readonly Color BoxExhaust = new Color(1f, 0.3f, 0.9f);
		public static readonly Color BoxFree = new Color(1f, 1f, 1f);
		public static readonly Color BoxOpen = new Color(0.55f, 0.55f, 0.55f);
	}

	/// <summary>
	/// Fenetre des outils de developpement, ouverte depuis la fenetre des
	/// reglages quand la case "Curseurs de developpement" est cochee :
	///  - pipette du sol (en vol) : la couleur du terrain sous le vaisseau, et
	///    celle que Losket en tire pour la poussiere d'un astre sans config,
	///    avec leur valeur hexadecimale a copier - de quoi ecrire un noeud
	///    LOSKET_BODY_DUST pour une planete de mod ;
	///  - boites des pieces deployables : l'enveloppe de depot (LosketEnvelope) ;
	///  - limites des tuiles : ce que le motif Tuiles lit de la texture.
	/// L'outil "apercu applique au vaisseau" vit, lui, dans la fenetre de
	/// l'apercu (LosketPreviewWindow).
	/// </summary>
	public class LosketDevWindow : MonoBehaviour
	{
		private const string LockId = "LosketDevWindow";

		private static LosketDevWindow instance;

		private bool visible;
		private Rect windowRect = new Rect(560f, 420f, 340f, 0f);
		private bool inputLocked;
		private string status = "";
		private string shownStatus = "";
		private float statusUntil;

		// Releve du sol, refait deux fois par seconde hors d'OnGUI : la fenetre
		// affiche le meme etat a la passe Layout et aux suivantes.
		private float nextSample;
		private bool inFlight;
		private string bodyName = "";
		private bool hasConfig;
		private Color configColor;
		private bool groundKnown;
		private Color groundRaw;
		private Color groundDust;

		// Legendes : figees a la passe Layout, les cases les font apparaitre
		// en cours de passe.
		private bool showBoxLegend;
		private bool showTileLegend;

		public static void Toggle()
		{
			if (instance == null) {
				var go = new GameObject("LosketDevWindow");
				DontDestroyOnLoad(go);
				instance = go.AddComponent<LosketDevWindow>();
			}
			instance.visible = !instance.visible;
			if (instance.visible) {
				instance.Sample();
			} else {
				instance.ReleaseLock();
			}
		}

		private void Update()
		{
			if (!visible) {
				return;
			}
			// Case decochee : la fenetre n'a plus lieu d'etre.
			if (!LosketSettings.DevUI()) {
				visible = false;
				ReleaseLock();
				return;
			}
			if (Time.realtimeSinceStartup >= nextSample) {
				Sample();
			}
		}

		private void Sample()
		{
			nextSample = Time.realtimeSinceStartup + 0.5f;
			var vessel = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
			inFlight = vessel != null && vessel.mainBody != null;
			groundKnown = false;
			hasConfig = false;
			if (!inFlight) {
				return;
			}
			var body = vessel.mainBody;
			bodyName = body.bodyName;
			hasConfig = LosketBootstrap.TryGetConfiguredDust(body, out configColor);
			Color raw;
			if (LosketGround.TryQuadColor(LosketGround.QuadUnder(vessel, 10000f), out raw)) {
				groundKnown = true;
				groundRaw = raw;
				groundDust = LosketGround.ToDust(raw);
			}
		}

		private void OnGUI()
		{
			if (!visible || !(HighLogic.LoadedSceneIsFlight || HighLogic.LoadedSceneIsEditor)) {
				ReleaseLock();
				return;
			}

			GUI.skin = HighLogic.Skin;
			windowRect = GUILayout.Window(GetInstanceID(), windowRect, DrawWindow,
				Localizer.Format("#LOC_Losket_Dev_Title"));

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
			// --- Pipette du sol ---
			GUILayout.Label(Localizer.Format("#LOC_Losket_Dev_Ground"));
			if (!inFlight) {
				GUILayout.Label(Localizer.Format("#LOC_Losket_Dev_GroundFlightOnly"));
			} else {
				GUILayout.Label(Localizer.Format("#LOC_Losket_Dev_Body", bodyName));
				ColorRow(Localizer.Format("#LOC_Losket_Dev_GroundRaw"), groundKnown, groundRaw);
				ColorRow(Localizer.Format("#LOC_Losket_Dev_GroundDust"), groundKnown, groundDust);
				ColorRow(Localizer.Format("#LOC_Losket_Dev_GroundConfig"), hasConfig, configColor);
				GUI.enabled = groundKnown;
				if (GUILayout.Button(Localizer.Format("#LOC_Losket_Dev_CopyNode"))) {
					GUIUtility.systemCopyBuffer =
						"LOSKET_BODY_DUST\r\n{\r\n\tbody = " + bodyName + "\r\n\tcolor = #" +
						ColorUtility.ToHtmlStringRGB(groundDust) + "\r\n}\r\n";
					Say(Localizer.Format("#LOC_Losket_Dev_NodeCopied", bodyName));
				}
				GUI.enabled = true;
				// Toujours la meme suite de controles : la ligne reste, vide.
				GUILayout.Label(groundKnown ? " " : Localizer.Format("#LOC_Losket_Dev_GroundNone"));
			}

			// --- Boites des pieces deployables ---
			GUILayout.Space(6f);
			var boxes = GUILayout.Toggle(LosketDev.Boxes, Localizer.Format("#LOC_Losket_Dev_Boxes"));
			if (boxes != LosketDev.Boxes) {
				LosketDev.Boxes = boxes;
			}
			if (Event.current.type == EventType.Layout) {
				showBoxLegend = LosketDev.Boxes;
				showTileLegend = LosketDev.TileLimits;
			}
			if (showBoxLegend) {
				Legend(LosketDev.BoxBurn, "#LOC_Losket_Dev_BoxBurn");
				Legend(LosketDev.BoxDust, "#LOC_Losket_Dev_BoxDust");
				Legend(LosketDev.BoxExhaust, "#LOC_Losket_Dev_BoxExhaust");
				Legend(LosketDev.BoxFree, "#LOC_Losket_Dev_BoxFree");
				Legend(LosketDev.BoxOpen, "#LOC_Losket_Dev_BoxOpen");
			}

			// --- Limites des tuiles ---
			GUILayout.Space(6f);
			var limits = GUILayout.Toggle(LosketDev.TileLimits,
				Localizer.Format("#LOC_Losket_Dev_Tiles"));
			if (limits != LosketDev.TileLimits) {
				LosketDev.TileLimits = limits;
			}
			if (showTileLegend) {
				// Les couleurs du shader (LosketBurnOverlay.cginc, _TileDebug).
				Legend(new Color(0.2f, 1f, 1f), "#LOC_Losket_Dev_TileSeam");
				Legend(new Color(0.1f, 0.8f, 0.2f), "#LOC_Losket_Dev_TileCeramic");
				Legend(new Color(1f, 0.55f, 0.1f), "#LOC_Losket_Dev_TileBare");
				Legend(new Color(0.7f, 0.3f, 1f), "#LOC_Losket_Dev_TileMetal");
				Legend(new Color(1f, 0.15f, 0.15f), "#LOC_Losket_Dev_TileNoMap");
			}

			// Message fige a la passe Layout, voir LosketVesselWindow.
			if (Event.current.type == EventType.Layout) {
				shownStatus = Time.realtimeSinceStartup < statusUntil ? status : "";
			}
			if (!string.IsNullOrEmpty(shownStatus)) {
				GUILayout.Label(shownStatus);
			}

			GUILayout.Space(8f);
			if (GUILayout.Button(Localizer.Format("#LOC_Losket_Win_Close"))) {
				visible = false;
				ReleaseLock();
			}

			GUI.DragWindow();
		}

		/// <summary>Une couleur : son nom, une pastille, sa valeur hexadecimale
		/// et un bouton pour la copier. Inconnue : la ligne reste, eteinte.</summary>
		private void ColorRow(string label, bool known, Color color)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(label, GUILayout.Width(120f));
			var rect = GUILayoutUtility.GetRect(36f, 20f, GUILayout.Width(36f), GUILayout.Height(20f));
			if (known && Event.current.type == EventType.Repaint) {
				var previous = GUI.color;
				GUI.color = new Color(color.r, color.g, color.b, 1f);
				GUI.DrawTexture(rect, Texture2D.whiteTexture);
				GUI.color = previous;
			}
			// Le diese est ajoute ici et dans le libelle, pas dans l'argument de
			// Localizer : une chaine qui commence par un diese y passe pour une
			// balise de traduction.
			var digits = known ? ColorUtility.ToHtmlStringRGB(color) : "";
			GUILayout.Label(known ? "#" + digits : "-", GUILayout.Width(72f));
			GUI.enabled = known;
			if (GUILayout.Button(Localizer.Format("#LOC_Losket_Win_Copy"))) {
				GUIUtility.systemCopyBuffer = "#" + digits;
				Say(Localizer.Format("#LOC_Losket_Dev_Copied", digits));
			}
			GUI.enabled = true;
			GUILayout.EndHorizontal();
		}

		/// <summary>Ligne de legende, ecrite dans la couleur qu'elle explique.</summary>
		private static void Legend(Color color, string tag)
		{
			var previous = GUI.contentColor;
			GUI.contentColor = color;
			GUILayout.Label(Localizer.Format(tag));
			GUI.contentColor = previous;
		}

		private void Say(string message)
		{
			status = message;
			statusUntil = Time.realtimeSinceStartup + 4f;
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

	/// <summary>
	/// Outil de developpement : dessine en fil de fer la boite de chaque piece
	/// deployable (panneau solaire, antenne, radiateur, parachute), en vol et
	/// dans l'editeur.
	///
	/// C'est l'enveloppe de depot de LosketEnvelope : la boite qui englobait la
	/// piece quand elle s'est marquee repliee, hors de laquelle rien n'est
	/// rendu. Une boite par type de marque enregistre (brulure, poussiere,
	/// panache) ; sans enveloppe enregistree, la boite que la piece aurait si
	/// elle se marquait maintenant, grise si elle a deja ete marquee deployee
	/// (plus de decoupage jusqu'au nettoyage).
	///
	/// Rien n'est ajoute a la scene : les traits sont traces apres le rendu de
	/// la camera (GL), par-dessus l'image, sans test de profondeur.
	/// </summary>
	public class LosketDevBoxes : MonoBehaviour
	{
		private struct Box
		{
			public Transform Frame;
			public Vector3 Min;
			public Vector3 Max;
			public Color Color;
		}

		private static LosketDevBoxes instance;
		private static Material lineMaterial;
		private static bool lineMaterialTried;

		private readonly List<Box> boxes = new List<Box>();
		private float nextSurvey;

		public static void Ensure()
		{
			if (instance == null) {
				var go = new GameObject("LosketDevBoxes");
				DontDestroyOnLoad(go);
				instance = go.AddComponent<LosketDevBoxes>();
			}
		}

		private void OnEnable()
		{
			Camera.onPostRender += OnCameraPostRender;
		}

		private void OnDisable()
		{
			Camera.onPostRender -= OnCameraPostRender;
		}

		private void Update()
		{
			if (!LosketDev.Boxes) {
				boxes.Clear();
				nextSurvey = 0f;
				return;
			}
			// Les boites suivent leur piece (elles sont dans son repere) ; leur
			// liste et leur taille ne sont relevees que deux fois par seconde.
			if (Time.realtimeSinceStartup < nextSurvey) {
				return;
			}
			nextSurvey = Time.realtimeSinceStartup + 0.5f;
			boxes.Clear();
			if (HighLogic.LoadedSceneIsFlight) {
				var vessels = FlightGlobals.VesselsLoaded;
				for (var v = 0; v < vessels.Count; v++) {
					if (vessels[v] != null && vessels[v].parts != null) {
						Survey(vessels[v].parts);
					}
				}
			} else if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null &&
			           EditorLogic.fetch.ship != null) {
				Survey(EditorLogic.fetch.ship.parts);
			}
		}

		private void Survey(List<Part> parts)
		{
			for (var i = 0; i < parts.Count; i++) {
				var part = parts[i];
				if (part == null || !IsDeployable(part)) {
					continue;
				}
				var recorded = false;
				var open = false;
				var burn = part.FindModuleImplementing<ModuleLosketBurn>();
				if (burn != null) {
					recorded |= Add(part, burn.envState, burn.envMin, burn.envMax, LosketDev.BoxBurn);
					open |= burn.envState == LosketEnvelope.Open;
				}
				var dust = part.FindModuleImplementing<ModuleLosketDust>();
				if (dust != null) {
					recorded |= Add(part, dust.envState, dust.envMin, dust.envMax, LosketDev.BoxDust);
					open |= dust.envState == LosketEnvelope.Open;
				}
				var exhaust = part.FindModuleImplementing<ModuleLosketExhaust>();
				if (exhaust != null) {
					recorded |= Add(part, exhaust.envState, exhaust.envMin, exhaust.envMax,
						LosketDev.BoxExhaust);
					open |= exhaust.envState == LosketEnvelope.Open;
				}
				if (recorded) {
					continue;
				}
				Vector3 lo, hi;
				if (LosketOverlayRig.MeasurePartBounds(part, out lo, out hi)) {
					boxes.Add(new Box {
						Frame = part.transform, Min = lo, Max = hi,
						Color = open ? LosketDev.BoxOpen : LosketDev.BoxFree,
					});
				}
			}
		}

		private bool Add(Part part, int state, Vector3 min, Vector3 max, Color color)
		{
			if (state != LosketEnvelope.Stowed) {
				return false;
			}
			boxes.Add(new Box { Frame = part.transform, Min = min, Max = max, Color = color });
			return true;
		}

		/// <summary>Les pieces que suit LosketStowage, sans rien allouer.</summary>
		private static bool IsDeployable(Part part)
		{
			for (var i = 0; i < part.Modules.Count; i++) {
				var module = part.Modules[i];
				if (module is ModuleDeployablePart || module is ModuleParachute) {
					return true;
				}
			}
			return false;
		}

		private static bool IsSceneCamera(Camera cam)
		{
			if (HighLogic.LoadedSceneIsFlight) {
				return FlightCamera.fetch != null && cam == FlightCamera.fetch.mainCamera;
			}
			if (HighLogic.LoadedSceneIsEditor) {
				return EditorLogic.fetch != null && cam == EditorLogic.fetch.editorCamera;
			}
			return false;
		}

		private void OnCameraPostRender(Camera cam)
		{
			if (boxes.Count == 0 || !LosketDev.Boxes || !IsSceneCamera(cam)) {
				return;
			}
			var material = LineMaterial();
			if (material == null) {
				return;
			}
			material.SetPass(0);
			GL.PushMatrix();
			GL.LoadProjectionMatrix(cam.projectionMatrix);
			for (var i = 0; i < boxes.Count; i++) {
				var box = boxes[i];
				if (box.Frame == null) {
					continue;
				}
				GL.modelview = cam.worldToCameraMatrix * box.Frame.localToWorldMatrix;
				GL.Begin(GL.LINES);
				GL.Color(box.Color);
				var a = box.Min;
				var b = box.Max;
				// Quatre aretes le long de chaque axe.
				for (var k = 0; k < 4; k++) {
					var u = (k & 1) == 0 ? 0f : 1f;
					var w = (k & 2) == 0 ? 0f : 1f;
					Edge(a, b, 0f, u, w, 1f, u, w);
					Edge(a, b, u, 0f, w, u, 1f, w);
					Edge(a, b, u, w, 0f, u, w, 1f);
				}
				GL.End();
			}
			GL.PopMatrix();
		}

		private static void Edge(Vector3 a, Vector3 b, float x0, float y0, float z0,
			float x1, float y1, float z1)
		{
			GL.Vertex3(Mathf.Lerp(a.x, b.x, x0), Mathf.Lerp(a.y, b.y, y0), Mathf.Lerp(a.z, b.z, z0));
			GL.Vertex3(Mathf.Lerp(a.x, b.x, x1), Mathf.Lerp(a.y, b.y, y1), Mathf.Lerp(a.z, b.z, z1));
		}

		/// <summary>Materiau des traits : le shader de couleur unie d'Unity,
		/// sans test de profondeur (les boites se voient a travers les
		/// pieces). Null si le jeu n'en fournit aucun.</summary>
		private static Material LineMaterial()
		{
			if (lineMaterial != null || lineMaterialTried) {
				return lineMaterial;
			}
			lineMaterialTried = true;
			var shader = Shader.Find("Hidden/Internal-Colored");
			if (shader == null) {
				shader = Shader.Find("Sprites/Default");
			}
			if (shader == null) {
				LosketBootstrap.LogWarning("boites de developpement : aucun shader de trait disponible");
				return null;
			}
			lineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
			lineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
			lineMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
			lineMaterial.SetInt("_Cull", (int)CullMode.Off);
			lineMaterial.SetInt("_ZWrite", 0);
			lineMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
			LosketBootstrap.Log("boites de developpement : traits traces avec " + shader.name);
			return lineMaterial;
		}

		private void OnDestroy()
		{
			if (instance == this) {
				instance = null;
			}
		}
	}
}
