using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Apercu de la brulure dans l'editeur : une rentree simulee sur TOUT le
	/// vaisseau, dont le joueur regle les conditions.
	///
	/// Le premier apercu etait par piece et sans reglage : chaque piece prenait
	/// le vent dans son propre repere (toujours par son -Y), a 65 % de brulure
	/// et a une temperature fixe. Sur un vaisseau, rien n'etait continu d'une
	/// piece a l'autre, le vent ne venait jamais du cote ou le vaisseau
	/// rentre, et le motif Tuiles - dont les trainees suivent le vent le long
	/// de la coque - n'avait pas de quoi en dessiner.
	///
	/// Ici l'etat est commun a toutes les pieces : allume ou eteint pour le
	/// vaisseau entier, avec une direction de vent donnee dans le repere du
	/// vaisseau (sa piece racine), la brulure accumulee, la temperature de
	/// pointe et la stabilite de la rentree. Chaque piece est dessinee comme
	/// elle le serait en vol dans ces conditions : meme repere de motif (celui
	/// de la racine, que le vol capture a son premier instant), meme fenetre
	/// de gradient a l'echelle du vaisseau, memes formules.
	///
	/// Le vent se regle par deux angles :
	///  - l'incidence, entre l'axe du vaisseau et sa trajectoire : 0 = le nez
	///    en avant, 90 = a plat, 180 = la queue en avant ;
	///  - le roulis, le cote qu'il presente : 0 = le ventre, 180 = le dos.
	/// Le nez est l'axe +Y de la piece racine et le ventre son axe +Z : c'est
	/// la convention de KSP pour un vaisseau (un avion pose dans le hangar a
	/// son +Y vers l'avant et son +Z vers le sol).
	/// </summary>
	public static class LosketPreview
	{
		/// <summary>Vrai tant que l'apercu est allume (editeur seulement).</summary>
		public static bool Active { get; private set; }

		/// <summary>Incidence en degres, 0..180.</summary>
		public static float Incidence = 60f;
		/// <summary>Roulis en degres, -180..180, 0 = ventre au vent.</summary>
		public static float Roll;
		/// <summary>Brulure accumulee, 0..1 : ce qu'affiche le menu d'une piece
		/// en vol.</summary>
		public static float Burn = 0.65f;
		/// <summary>Temperature de peau de pointe, en kelvins : donne la teinte
		/// du revenu, entre les seuils de chaque piece.</summary>
		public static float Temperature = 600f;
		/// <summary>Stabilite de la rentree, 0..1 : 1 = orientation tenue, la
		/// brulure reste du cote au vent ; 0 = vaisseau en vrille, elle fait
		/// le tour.</summary>
		public static float Stability = 0.8f;

		public const float TemperatureMin = 300f;
		public const float TemperatureMax = 1000f;

		public static void Toggle()
		{
			Set(!Active);
		}

		public static void Set(bool on)
		{
			on = on && HighLogic.LoadedSceneIsEditor;
			if (Active == on) {
				return;
			}
			Active = on;
			LosketPreviewWindow.Show(on);
		}

		/// <summary>Repere du vaisseau en construction : sa piece racine. Null
		/// s'il n'y a pas de vaisseau.</summary>
		public static Transform Root
		{
			get
			{
				var root = HighLogic.LoadedSceneIsEditor ? EditorLogic.RootPart : null;
				return root != null ? root.transform : null;
			}
		}

		/// <summary>Direction du vaisseau sur sa trajectoire, espace monde : les
		/// faces qui la regardent sont celles qui brulent. frame : le repere du
		/// vaisseau, ou celui de la piece s'il n'y a pas de vaisseau.</summary>
		public static Vector3 Direction(Transform frame)
		{
			var nose = frame.up;
			var windward = Quaternion.AngleAxis(Roll, nose) * frame.forward;
			var a = Incidence * Mathf.Deg2Rad;
			return (Mathf.Cos(a) * nose + Mathf.Sin(a) * windward).normalized;
		}

		private static float windowTime = -1f;
		private static float windowIncidence, windowRoll;
		private static int windowParts;
		private static bool windowKnown;
		private static float windowMin;
		private static float windowRange;

		/// <summary>
		/// Fenetre du gradient d'etalement le long du vent, dans le repere de la
		/// racine : du bord au vent du vaisseau a son bord oppose. Le pendant
		/// editeur de ModuleLosketBurn.RecomputePatternWindow, la meme pour
		/// toutes les pieces. Elle prend ici l'etendue reelle des pieces
		/// (leurs maillages) : le vol se contente de leurs origines et d'une
		/// marge, ce qui revient au meme sur un vaisseau de plusieurs pieces
		/// mais reduirait a trois metres l'apercu d'une grande piece seule.
		/// Refaite quelques fois par seconde, ou des que le vent tourne.
		/// Faux sans vaisseau.
		/// </summary>
		public static bool PatternWindow(out float min, out float range)
		{
			var ship = EditorLogic.fetch != null ? EditorLogic.fetch.ship : null;
			var count = ship != null ? ship.parts.Count : 0;
			if (Time.realtimeSinceStartup - windowTime > 0.2f || windowIncidence != Incidence ||
			    windowRoll != Roll || windowParts != count) {
				windowTime = Time.realtimeSinceStartup;
				windowIncidence = Incidence;
				windowRoll = Roll;
				windowParts = count;
				windowKnown = false;
				var root = Root;
				if (root != null && ship != null) {
					var dir = Direction(root);
					var lo = float.MaxValue;
					var hi = float.MinValue;
					var parts = ship.parts;
					for (var i = 0; i < parts.Count; i++) {
						if (parts[i] == null) {
							continue;
						}
						// Boite englobante en axes monde, projetee sur le vent.
						var b = parts[i].GetPartRendererBound();
						var c = Vector3.Dot(b.center - root.position, dir);
						var e = Mathf.Abs(dir.x) * b.extents.x + Mathf.Abs(dir.y) * b.extents.y +
						        Mathf.Abs(dir.z) * b.extents.z;
						lo = Mathf.Min(lo, c - e);
						hi = Mathf.Max(hi, c + e);
					}
					if (lo < hi) {
						const float margin = 0.1f;
						windowMin = lo - margin;
						windowRange = hi - lo + 2f * margin;
						windowKnown = true;
					}
				}
			}
			min = windowMin;
			range = windowRange;
			return windowKnown;
		}

		private static float hullTime = -1f;
		private static LosketHull hull;

		/// <summary>Repere de coque (LosketHull) du vaisseau en construction, dans
		/// le repere de la racine. Le pendant editeur de
		/// ModuleLosketBurn.EnsureHull, remesure une fois par seconde : on pose
		/// et on retire des pieces.</summary>
		public static LosketHull Hull()
		{
			if (hullTime < 0f || Time.realtimeSinceStartup - hullTime > 1f) {
				hullTime = Time.realtimeSinceStartup;
				var ship = EditorLogic.fetch != null ? EditorLogic.fetch.ship : null;
				var root = Root;
				hull = ship != null && root != null
					? LosketHull.Measure(ship.parts).In(root.worldToLocalMatrix)
					: new LosketHull();
			}
			return hull;
		}
	}

	/// <summary>
	/// Petite fenetre des conditions de l'apercu : un cardan pour la direction
	/// du vent et trois curseurs. Elle vit avec l'apercu - l'ouvrir l'allume,
	/// la fermer l'eteint.
	/// </summary>
	public class LosketPreviewWindow : MonoBehaviour
	{
		private const string LockId = "LosketPreviewWindow";
		private const float PadSize = 168f;
		/// <summary>Pas du cardan, en degres.</summary>
		private const float Snap = 5f;

		private static LosketPreviewWindow instance;
		private static Texture2D padTexture;
		private static Texture2D dotTexture;

		private Rect windowRect = new Rect(920f, 120f, 250f, 0f);
		private bool inputLocked;
		private readonly List<ModuleLosketBurn> modules = new List<ModuleLosketBurn>();
		private int shown;
		private int skipped;
		private float nextSurvey;

		// Outil de developpement "apercu applique au vaisseau" : nombre de
		// pieces qui portent une brulure posee, et dernier message. Les lignes
		// de l'outil sont figees a la passe Layout.
		private int baked;
		private bool showBake;
		private int shownBaked;
		private string status = "";
		private string shownStatus = "";
		private float statusUntil;

		public static void Show(bool on)
		{
			if (on && instance == null) {
				// Pas de DontDestroyOnLoad : la fenetre disparait avec l'editeur,
				// et l'apercu avec elle (OnDestroy).
				var go = new GameObject("LosketPreviewWindow");
				instance = go.AddComponent<LosketPreviewWindow>();
			} else if (!on && instance != null) {
				Destroy(instance.gameObject);
				instance = null;
			}
		}

		private void Update()
		{
			if (Time.realtimeSinceStartup < nextSurvey) {
				return;
			}
			// Pieces qui montrent l'apercu, et celles qui n'en montrent pas
			// parce que la brulure ne les concerne pas ("Affecte par").
			nextSurvey = Time.realtimeSinceStartup + 0.5f;
			LosketVesselStyle.Collect(modules);
			shown = 0;
			skipped = 0;
			baked = 0;
			for (var i = 0; i < modules.Count; i++) {
				if (modules[i].BurnEnabled) {
					shown++;
				} else {
					skipped++;
				}
				if (modules[i].bakedBurn && modules[i].dose > 0f) {
					baked++;
				}
			}
			modules.Clear();
		}

		private void OnGUI()
		{
			if (!HighLogic.LoadedSceneIsEditor) {
				LosketPreview.Set(false);
				return;
			}
			GUI.skin = HighLogic.Skin;
			windowRect = GUILayout.Window(GetInstanceID(), windowRect, DrawWindow,
				Localizer.Format("#LOC_Losket_Preview_Title"));

			// Bloque les clics de l'editeur sous la fenetre.
			var hover = windowRect.Contains(new Vector2(Input.mousePosition.x,
				Screen.height - Input.mousePosition.y));
			if (hover && !inputLocked) {
				InputLockManager.SetControlLock(ControlTypes.EDITOR_UI, LockId);
				inputLocked = true;
			} else if (!hover && inputLocked) {
				ReleaseLock();
			}
		}

		private void DrawWindow(int id)
		{
			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Wind"));
			Centered(Localizer.Format("#LOC_Losket_Preview_Back"));
			GUILayout.BeginHorizontal();
			GUILayout.FlexibleSpace();
			DrawPad(GUILayoutUtility.GetRect(PadSize, PadSize,
				GUILayout.Width(PadSize), GUILayout.Height(PadSize)));
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			Centered(Localizer.Format("#LOC_Losket_Preview_Belly"));
			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Angles",
				LosketPreview.Incidence.ToString("0"), LosketPreview.Roll.ToString("0")));
			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_PadHint"));

			GUILayout.Space(6f);
			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Burn") + " : " +
				LosketPreview.Burn.ToString("P0"));
			LosketPreview.Burn = Mathf.Round(
				GUILayout.HorizontalSlider(LosketPreview.Burn, 0f, 1f) * 100f) / 100f;

			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Temperature") + " : " +
				LosketPreview.Temperature.ToString("0") + " K");
			LosketPreview.Temperature = Mathf.Round(GUILayout.HorizontalSlider(LosketPreview.Temperature,
				LosketPreview.TemperatureMin, LosketPreview.TemperatureMax) / 10f) * 10f;

			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Stability") + " : " +
				LosketPreview.Stability.ToString("P0"));
			LosketPreview.Stability = Mathf.Round(
				GUILayout.HorizontalSlider(LosketPreview.Stability, 0f, 1f) * 20f) / 20f;

			GUILayout.Space(6f);
			GUILayout.Label(Localizer.Format("#LOC_Losket_Preview_Parts", shown));
			// Toujours la meme suite de controles : la ligne reste, vide.
			GUILayout.Label(skipped > 0
				? Localizer.Format("#LOC_Losket_Preview_Skipped", skipped) : " ");

			// Outil de developpement : la brulure de l'apercu posee sur le
			// vaisseau, dans les champs que le vol remplit. Enregistree avec
			// lui, elle est gardee au lancement (ModuleLosketBurn.BakePreview).
			if (Event.current.type == EventType.Layout) {
				showBake = LosketSettings.DevUI();
				shownBaked = baked;
				shownStatus = Time.realtimeSinceStartup < statusUntil ? status : "";
			}
			if (showBake) {
				GUILayout.Space(6f);
				if (GUILayout.Button(Localizer.Format("#LOC_Losket_Preview_Bake"))) {
					var n = LosketVesselStyle.BakePreview();
					Say(n > 0
						? Localizer.Format("#LOC_Losket_Preview_BakeDone", n)
						: Localizer.Format("#LOC_Losket_Preview_BakeNone"));
					nextSurvey = 0f;
				}
				GUI.enabled = shownBaked > 0;
				if (GUILayout.Button(Localizer.Format("#LOC_Losket_Preview_Unbake"))) {
					Say(Localizer.Format("#LOC_Losket_Preview_UnbakeDone",
						LosketVesselStyle.ClearBake()));
					nextSurvey = 0f;
				}
				GUI.enabled = true;
				// Toujours la meme suite de controles : la ligne reste.
				GUILayout.Label(!string.IsNullOrEmpty(shownStatus)
					? shownStatus
					: shownBaked > 0 ? Localizer.Format("#LOC_Losket_Preview_Baked", shownBaked) : " ");
			}

			GUILayout.Space(6f);
			if (GUILayout.Button(Localizer.Format("#LOC_Losket_PreviewHide"))) {
				LosketPreview.Set(false);
			}

			GUI.DragWindow();
		}

		private void Say(string message)
		{
			status = message;
			statusUntil = Time.realtimeSinceStartup + 5f;
		}

		private static void Centered(string text)
		{
			GUILayout.BeginHorizontal();
			GUILayout.FlexibleSpace();
			GUILayout.Label(text);
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
		}

		/// <summary>
		/// Le cardan : un disque ou un point donne la direction du vent. Le
		/// centre, c'est le nez en avant ; on s'en ecarte avec l'incidence, le
		/// bord etant la queue en avant ; le cote ou l'on s'ecarte est celui que
		/// le vaisseau presente au vent, ventre en bas et dos en haut - le
		/// vaisseau vu de derriere. Le cercle du milieu marque 90 degres.
		/// </summary>
		private void DrawPad(Rect rect)
		{
			EnsureTextures();
			var centre = rect.center;
			var radius = rect.width * 0.5f - 6f;

			var e = Event.current;
			var control = GUIUtility.GetControlID(FocusType.Passive);
			switch (e.GetTypeForControl(control)) {
				case EventType.MouseDown:
					if (e.button == 0 && rect.Contains(e.mousePosition)) {
						GUIUtility.hotControl = control;
						SetFromPad(e.mousePosition - centre, radius);
						e.Use();
					}
					break;
				case EventType.MouseDrag:
					if (GUIUtility.hotControl == control) {
						SetFromPad(e.mousePosition - centre, radius);
						e.Use();
					}
					break;
				case EventType.MouseUp:
					if (GUIUtility.hotControl == control) {
						GUIUtility.hotControl = 0;
						e.Use();
					}
					break;
				case EventType.Repaint:
					GUI.DrawTexture(rect, padTexture);
					// Sur le dessin, y descend : le ventre (roulis 0) est en bas.
					var r = LosketPreview.Incidence / 180f * radius;
					var a = LosketPreview.Roll * Mathf.Deg2Rad;
					var dot = centre + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r;
					GUI.DrawTexture(new Rect(dot.x - 7f, dot.y - 7f, 14f, 14f), dotTexture);
					break;
			}
		}

		private static void SetFromPad(Vector2 offset, float radius)
		{
			var incidence = Mathf.Clamp01(offset.magnitude / radius) * 180f;
			LosketPreview.Incidence = Mathf.Round(incidence / Snap) * Snap;
			// Au centre le roulis n'a pas de sens : on garde le dernier.
			if (offset.magnitude > 3f) {
				var roll = Mathf.Atan2(offset.x, offset.y) * Mathf.Rad2Deg;
				LosketPreview.Roll = Mathf.Round(roll / Snap) * Snap;
			}
		}

		/// <summary>Fond du cardan et point, dessines une fois : IMGUI n'a pas
		/// de cercle.</summary>
		private static void EnsureTextures()
		{
			if (padTexture != null && dotTexture != null) {
				return;
			}
			const int size = 168;
			var half = size * 0.5f;
			var radius = half - 6f;
			var pad = new Color32[size * size];
			for (var y = 0; y < size; y++) {
				for (var x = 0; x < size; x++) {
					var dx = x + 0.5f - half;
					var dy = y + 0.5f - half;
					var d = Mathf.Sqrt(dx * dx + dy * dy);
					// Disque sombre, bord et cercle des 90 degres clairs, croix
					// discrete ; tout est adouci sur un pixel.
					var disc = Mathf.Clamp01(radius + 0.5f - d);
					var line = Mathf.Max(
						Mathf.Clamp01(1.2f - Mathf.Abs(d - radius)),
						0.7f * Mathf.Clamp01(1.2f - Mathf.Abs(d - radius * 0.5f)));
					var cross = d < radius
						? 0.3f * Mathf.Clamp01(1f - Mathf.Min(Mathf.Abs(dx), Mathf.Abs(dy))) : 0f;
					var light = Mathf.Max(line, cross);
					var v = (byte)(40 + 180 * light);
					var alpha = (byte)(255 * Mathf.Max(disc * 0.85f, line));
					pad[y * size + x] = new Color32(v, v, v, alpha);
				}
			}
			padTexture = NewTexture(size, pad);

			const int dotSize = 14;
			var dot = new Color32[dotSize * dotSize];
			for (var y = 0; y < dotSize; y++) {
				for (var x = 0; x < dotSize; x++) {
					var dx = x + 0.5f - dotSize * 0.5f;
					var dy = y + 0.5f - dotSize * 0.5f;
					var d = Mathf.Sqrt(dx * dx + dy * dy);
					var alpha = (byte)(255 * Mathf.Clamp01(dotSize * 0.5f - 0.5f - d));
					// Orange de l'interface de KSP, cerne de sombre.
					var core = Mathf.Clamp01(dotSize * 0.5f - 2.5f - d);
					dot[y * dotSize + x] = new Color32(
						(byte)(40 + 215 * core), (byte)(30 + 140 * core), (byte)(20 + 10 * core), alpha);
				}
			}
			dotTexture = NewTexture(dotSize, dot);
		}

		private static Texture2D NewTexture(int size, Color32[] pixels)
		{
			var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
			tex.SetPixels32(pixels);
			tex.wrapMode = TextureWrapMode.Clamp;
			tex.Apply(false, true);
			return tex;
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
			// Fenetre detruite avec la scene de l'editeur : l'apercu s'eteint.
			LosketPreview.Set(false);
		}
	}
}
