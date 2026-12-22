using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Losket
{
	/// <summary>
	/// Reconnait la voile (et les suspentes) d'un parachute, que Losket ne
	/// marque jamais : elle est pliee dans son sac pendant la rentree. Le
	/// boitier et le capot, eux, restent des coques comme les autres.
	///
	/// Le noeud de la voile est celui que le module de parachute declare
	/// lui-meme dans le .cfg de la piece ; tout ce qui est accroche dessous est
	/// de la voile. On ne devine ni sur la texture ni sur la categorie :
	///  - KSP (et les mods qui s'en servent, Knes...) : ModuleParachute.canopyName ;
	///  - RealChute (et Custom Parachute Message, qui y ajoute son modele) :
	///    RealChuteModule.parachutes[].parachuteName, relu a chaque fois car
	///    son editeur change de modele de voile ;
	///  - RealChuteLite, livre avec FAR : RealChuteFAR.canopyName.
	/// Les deux derniers sont facultatifs et lus par reflexion.
	///
	/// L'enveloppe de depot (LosketEnvelope) ne suffisait pas : elle ne connait
	/// pas RealChute, et une voile ouverte alors que la suie se depose encore
	/// (plus de 200 m/s) la desactivait, d'ou une voile brulee (issue #17).
	/// </summary>
	internal static class LosketCanopy
	{
		private const BindingFlags Any =
			BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		private static readonly Dictionary<string, FieldInfo> fields =
			new Dictionary<string, FieldInfo>();

		/// <summary>Noms des noeuds de voile declares par la piece. Vide si
		/// elle n'a pas de parachute.</summary>
		public static void CollectNames(Part part, List<string> result)
		{
			result.Clear();
			if (part.Modules == null) {
				return;
			}
			for (var i = 0; i < part.Modules.Count; i++) {
				var module = part.Modules[i];
				if (module == null) {
					continue;
				}
				var stock = module as ModuleParachute;
				if (stock != null) {
					Add(stock.canopyName, result);
				} else if (module.moduleName == "RealChuteModule") {
					var chutes = Read(module, "parachutes") as IEnumerable;
					if (chutes == null) {
						continue;
					}
					foreach (var chute in chutes) {
						if (chute != null) {
							Add(Read(chute, "parachuteName") as string, result);
							// Voile d'origine, reprise si le modele choisi manque.
							Add(Read(chute, "baseParachuteName") as string, result);
						}
					}
				} else if (module.moduleName == "RealChuteFAR") {
					Add(Read(module, "canopyName") as string, result);
				}
			}
		}

		/// <summary>Vrai si t est un noeud de voile de la piece, ou accroche
		/// dessous.</summary>
		public static bool IsUnder(Transform t, Transform partTransform, List<string> names)
		{
			if (names.Count == 0) {
				return false;
			}
			while (t != null && t != partTransform) {
				if (names.Contains(t.name)) {
					return true;
				}
				t = t.parent;
			}
			return false;
		}

		private static void Add(string name, List<string> result)
		{
			if (!string.IsNullOrEmpty(name) && !result.Contains(name)) {
				result.Add(name);
			}
		}

		/// <summary>Valeur d'un champ, null s'il n'existe pas (interface du mod
		/// changee : signale une fois au journal).</summary>
		private static object Read(object target, string name)
		{
			var type = target.GetType();
			var key = type.FullName + "." + name;
			FieldInfo field;
			if (!fields.TryGetValue(key, out field)) {
				field = type.GetField(name, Any);
				fields[key] = field;
				if (field == null) {
					LosketBootstrap.Log("Champ " + key + " introuvable (interface changee) : " +
						"les voiles de ce parachute peuvent etre marquees");
				}
			}
			return field != null ? field.GetValue(target) : null;
		}
	}
}
