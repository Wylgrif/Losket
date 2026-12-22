using System;
using System.Collections.Generic;

namespace Losket
{
	/// <summary>
	/// Config automatique d'une piece : un noeud LOSKET pose dans son PART, par
	/// le mod de la piece ou par un patch ModuleManager, comme on y pose un
	/// noeud VABORGANIZER.
	///
	///   @PART[maPiece]:NEEDS[Losket]
	///   {
	///       %LOSKET
	///       {
	///           %preset = Tiles
	///           %tileShield = Flight15
	///       }
	///   }
	///
	/// Cles, toutes facultatives (une par ligne) :
	///  - preset : preregle de brulure livre avec le mod (Soot, SootGrey,
	///    Natural, Metal, Tiles, Streaks) ;
	///  - tileShield : type de bouclier du preregle Tuiles (Flight15, Flight13) ;
	///  - metalParts : motif Tuiles, les maillages sans tuiles brulent dans le
	///    style du preregle Metal (true) ou comme le bouclier (false) ;
	///  - affectedBy : None, Burn, Dust ou Both. Ne fait que restreindre le
	///    reglage du joueur : une piece ne recoit jamais un effet qu'il a coupe ;
	///  - exhaustHeat : hot ou cold, pour les moteurs de la piece que le nom ne
	///    laisse pas deviner (helice, soufflante) ;
	///  - toute valeur d'un preregle enregistre (sootR, bleach, tileLeak...,
	///    voir LosketBurnStyle) : elle remplace celle du preregle, et la piece
	///    passe a Personnalise.
	///
	/// La config s'applique une fois, quand Losket decouvre la piece : sortie de
	/// la liste de l'editeur, ou piece d'un vaisseau enregistre avant que Losket
	/// ne la connaisse. Ensuite les reglages sont ceux du joueur ; le bouton
	/// "Automatique" de la fenetre "Vaisseau entier" la reapplique.
	/// </summary>
	public class LosketPartConfig
	{
		public const string NodeName = "LOSKET";

		/// <summary>Cle de preregle, null si la config n'en donne pas.</summary>
		public string Preset;
		public string TileShield;
		public bool? MetalParts;
		public string AffectedBy;
		/// <summary>"hot" ou "cold", null si la config n'en dit rien.</summary>
		public string ExhaustHeat;

		/// <summary>Le noeud lu, garde pour ses valeurs de style.</summary>
		private ConfigNode node;
		private bool hasStyle;

		/// <summary>Une entree par nom de piece, avec le PART dont elle a ete
		/// lue : un rechargement de la base de donnees (ModuleManager) refait les
		/// pieces, et l'entree se relit d'elle-meme.</summary>
		private struct Entry
		{
			public ConfigNode Source;
			public LosketPartConfig Config;
		}

		private static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();

		/// <summary>Config de la piece, null si elle n'en a pas ou si les
		/// configs par piece sont coupees (LOSKET_SETTINGS, partConfigs).</summary>
		public static LosketPartConfig For(Part part)
		{
			return part != null && LosketBootstrap.PartConfigs ? For(part.partInfo) : null;
		}

		private static LosketPartConfig For(AvailablePart info)
		{
			if (info == null || string.IsNullOrEmpty(info.name) || info.partConfig == null) {
				return null;
			}
			Entry entry;
			if (cache.TryGetValue(info.name, out entry) &&
			    ReferenceEquals(entry.Source, info.partConfig)) {
				return entry.Config;
			}
			entry = new Entry {
				Source = info.partConfig,
				Config = Read(info.partConfig.GetNode(NodeName), info.name),
			};
			cache[info.name] = entry;
			return entry.Config;
		}

		/// <summary>"Affecte par" d'une piece que le joueur n'a pas regle : son
		/// defaut, restreint par la config de la piece si elle en a une.</summary>
		public static string Affected(Part part, string playerDefault)
		{
			var config = For(part);
			return config != null && config.AffectedBy != null
				? Restrict(playerDefault, config.AffectedBy) : playerDefault;
		}

		/// <summary>Ce que les deux reglages "Affecte par" ont en commun.</summary>
		public static string Restrict(string current, string limit)
		{
			var burn = HasBurn(current) && HasBurn(limit);
			var dust = HasDust(current) && HasDust(limit);
			if (burn && dust) {
				return LosketKeys.AffectedBoth;
			}
			if (burn) {
				return LosketKeys.AffectedBurn;
			}
			return dust ? LosketKeys.AffectedDust : LosketKeys.AffectedNone;
		}

		private static bool HasBurn(string key)
		{
			return key == LosketKeys.AffectedBurn || key == LosketKeys.AffectedBoth;
		}

		private static bool HasDust(string key)
		{
			return key == LosketKeys.AffectedDust || key == LosketKeys.AffectedBoth;
		}

		/// <summary>Pose la config sur le module de brulure de la piece.</summary>
		public void ApplyTo(ModuleLosketBurn m)
		{
			// Avant le preregle : c'est le preregle Tuiles qui lit le type de
			// bouclier.
			if (TileShield != null) {
				m.tileShield = TileShield;
			}
			if (MetalParts.HasValue) {
				m.tileMetalParts = MetalParts.Value;
			}
			if (Preset != null) {
				m.ApplyPreset(Preset);
			}
			if (hasStyle) {
				var style = LosketBurnStyle.From(m, "");
				if (style.ReadValues(node)) {
					style.ApplyTo(m);
					m.MarkCustomised();
				}
			}
			if (AffectedBy != null) {
				m.affectedBy = Restrict(string.IsNullOrEmpty(m.affectedBy)
					? LosketSettings.DefaultAffectedKey() : m.affectedBy, AffectedBy);
			}
		}

		private static LosketPartConfig Read(ConfigNode n, string partName)
		{
			if (n == null) {
				return null;
			}
			var config = new LosketPartConfig { node = n };

			var preset = n.GetValue("preset");
			if (!string.IsNullOrEmpty(preset)) {
				preset = preset.Trim();
				config.Preset = Match(preset, LosketKeys.BuiltInPresets);
				if (config.Preset == null && LosketKeys.IsUserPreset(preset)) {
					// Preregle du joueur : garde tel quel, sans effet s'il manque.
					config.Preset = preset;
				}
				if (config.Preset == null) {
					Warn(partName, "preset", preset, LosketKeys.BuiltInPresets);
				}
			}

			var shield = n.GetValue("tileShield");
			if (!string.IsNullOrEmpty(shield)) {
				config.TileShield = Match(shield.Trim(), LosketKeys.ShieldOptions);
				if (config.TileShield == null) {
					Warn(partName, "tileShield", shield, LosketKeys.ShieldOptions);
				}
			}

			var metal = false;
			if (n.TryGetValue("metalParts", ref metal)) {
				config.MetalParts = metal;
			}

			var affected = n.GetValue("affectedBy");
			if (!string.IsNullOrEmpty(affected)) {
				config.AffectedBy = Match(affected.Trim(), LosketKeys.AffectedOptions);
				if (config.AffectedBy == null) {
					Warn(partName, "affectedBy", affected, LosketKeys.AffectedOptions);
				}
			}

			var heat = n.GetValue("exhaustHeat");
			if (!string.IsNullOrEmpty(heat)) {
				config.ExhaustHeat = Match(heat.Trim(), HeatOptions);
				if (config.ExhaustHeat == null) {
					Warn(partName, "exhaustHeat", heat, HeatOptions);
				}
			}

			// Valeurs de style en plus du preregle : lues a blanc pour savoir
			// s'il y en a.
			config.hasStyle = new LosketBurnStyle().ReadValues(n);
			return config;
		}

		private static readonly string[] HeatOptions = { "hot", "cold" };

		/// <summary>La valeur telle que le mod l'ecrit (casse du tableau), null
		/// si elle n'en fait pas partie.</summary>
		private static string Match(string value, string[] options)
		{
			for (var i = 0; i < options.Length; i++) {
				if (string.Equals(options[i], value, StringComparison.OrdinalIgnoreCase)) {
					return options[i];
				}
			}
			return null;
		}

		private static void Warn(string partName, string key, string value, string[] options)
		{
			LosketBootstrap.LogWarning("config LOSKET de la piece " + partName + " : " + key + " = " +
				value + " inconnu, ignore (valeurs : " + string.Join(", ", options) + ")");
		}

		/// <summary>Lit toutes les configs une fois les pieces chargees : les
		/// valeurs mal ecrites sont signalees au demarrage et non a la premiere
		/// pose de la piece, et le journal dit combien de pieces en ont une.</summary>
		public static void LogSummary()
		{
			if (!LosketBootstrap.PartConfigs) {
				LosketBootstrap.Log("configs automatiques par piece coupees (LOSKET_SETTINGS, partConfigs)");
				return;
			}
			if (PartLoader.LoadedPartsList == null) {
				return;
			}
			var count = 0;
			foreach (var info in PartLoader.LoadedPartsList) {
				if (For(info) != null) {
					count++;
				}
			}
			LosketBootstrap.Log(count + " piece(s) avec une config automatique (noeud LOSKET)");
		}
	}
}
