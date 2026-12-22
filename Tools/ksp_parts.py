"""Lecture des mods de pieces d'une install KSP, pour part_presets.py.

Rien d'autre que Python, numpy et Pillow. Quatre parties :
  - les .cfg (noeuds, commentaires, traductions) ;
  - la liste des pieces d'un mod et les configs LOSKET deja ecrites ;
  - l'ecriture des patchs ModuleManager ;
  - les apercus : la vignette que KSP a rangee dans un dossier @thumbs, et un
    rendu du modele .mu quand elle manque (ou pour voir l'autre cote).
"""
import fnmatch
import io
import os
import re
import struct
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from PIL import Image

# Memes valeurs que Source/Losket/LosketKeys.cs et LosketPartConfig.cs.
PRESETS = ["Soot", "SootGrey", "Natural", "Metal", "Tiles", "Streaks"]
SHIELDS = ["Flight15", "Flight13"]
AFFECTED = ["None", "Burn", "Dust", "Both"]
HEATS = ["hot", "cold"]
KEY_ORDER = ["preset", "tileShield", "metalParts", "affectedBy", "exhaustHeat"]


# --- Fichiers .cfg ----------------------------------------------------------

class Node:
    def __init__(self, name):
        self.name = name
        self.values = []
        self.nodes = []

    def get(self, key, default=None):
        for k, v in self.values:
            if k == key:
                return v
        return default

    def all(self, key):
        return [v for k, v in self.values if k == key]

    def children(self, name):
        return [n for n in self.nodes if n.name == name]


def read_text(path):
    with open(path, "rb") as f:
        data = f.read()
    try:
        return data.decode("utf-8-sig")
    except UnicodeDecodeError:
        return data.decode("latin-1")


def parse_cfg(text):
    """Texte d'un .cfg -> noeud racine. Tolerant, comme KSP."""
    root = Node("")
    stack = [root]
    pending = None
    for line in text.splitlines():
        line = line.split("//", 1)[0]
        for tok in re.split(r"([{}])", line):
            tok = tok.strip()
            if not tok:
                continue
            if tok == "{":
                node = Node(pending or "")
                pending = None
                stack[-1].nodes.append(node)
                stack.append(node)
            elif tok == "}":
                pending = None
                if len(stack) > 1:
                    stack.pop()
            elif "=" in tok and not re.match(r"^[@%&!+$-]?\w+\[", tok):
                key, value = tok.split("=", 1)
                stack[-1].values.append((key.strip(), value.strip()))
            else:
                pending = tok
    return root


def cfg_files(folder):
    for base, _, files in os.walk(folder):
        for f in files:
            if f.lower().endswith(".cfg"):
                yield os.path.join(base, f)


PART_LINE = re.compile(rb"^[ \t]*PART[ \t]*(:[^\r\n{]*)?[{\r\n/]", re.M)


def has_parts(folder):
    for path in cfg_files(folder):
        try:
            with open(path, "rb") as f:
                if PART_LINE.search(f.read()):
                    return True
        except OSError:
            pass
    return False


def list_mods(ksp):
    """Dossiers de GameData qui ajoutent au moins une piece."""
    gamedata = os.path.join(ksp, "GameData")
    folders = [d for d in sorted(os.listdir(gamedata), key=str.lower)
               if os.path.isdir(os.path.join(gamedata, d))]
    # Surtout de l'attente du disque : quelques fils suffisent a l'absorber.
    with ThreadPoolExecutor(8) as pool:
        found = list(pool.map(lambda d: has_parts(os.path.join(gamedata, d)), folders))
    return [d for d, ok in zip(folders, found) if ok]


# --- Pieces d'un mod --------------------------------------------------------

class PartInfo:
    def __init__(self, name, node, path):
        self.name = name
        self.node = node
        self.path = path
        self.title = name
        self.category = node.get("category", "")


def load_mod(ksp, mod):
    """(pieces, configs) : les pieces du mod, et les configs LOSKET que le mod
    leur donne deja, {nom de piece: {cle: valeur}}."""
    parts, texts, patches = {}, {}, []
    for path in cfg_files(os.path.join(ksp, "GameData", mod)):
        try:
            root = parse_cfg(read_text(path))
        except OSError:
            continue
        for n in root.nodes:
            head = n.name.split(":", 1)[0].strip()
            if head == "PART" and n.get("name"):
                name = n.get("name")
                parts.setdefault(name, PartInfo(name, n, path))
            elif head == "Localization":
                # Francais d'abord, puis anglais.
                for lang in ("en-us", "fr-fr"):
                    for block in n.children(lang):
                        for k, v in block.values:
                            if v and (lang == "fr-fr" or k not in texts):
                                texts[k] = v
            elif head.startswith("@PART["):
                patches.append(n)
    for p in parts.values():
        title = p.node.get("title", "")
        p.title = texts.get(title, title) or p.name
    configs = {}
    for p in parts.values():
        for n in p.node.nodes:
            if is_losket(n):
                configs[p.name] = losket_values(n)
    apply_patches(patches, parts, configs)
    return sorted(parts.values(), key=lambda p: (p.path.lower(), p.name)), configs


def is_losket(node):
    return node.name.lstrip("@%&!+").split(":", 1)[0].strip() == "LOSKET"


def losket_values(node):
    return {k.lstrip("@%&"): v for k, v in node.values}


def patch_names(head):
    """Noms (avec jokers) vises par @PART[a|b*]..., None si le patch filtre
    autrement (HAS) : on ne sait pas l'evaluer."""
    m = re.match(r"@PART\[([^\]]*)\]", head)
    if not m or ":HAS[" in head.upper():
        return None
    return [x.strip() for x in re.split(r"[|,]", m.group(1)) if x.strip()]


def apply_patches(patches, names, configs):
    """Ajoute a configs ce que des noeuds @PART donnent en LOSKET. Un nom sans
    joker est garde meme si la piece n'est pas dans l'install : une autre
    version du mod peut l'avoir."""
    for n in patches:
        wanted = patch_names(n.name)
        loskets = [c for c in n.nodes if is_losket(c)]
        if not wanted or not loskets:
            continue
        for w in wanted:
            hits = [p for p in names if fnmatch.fnmatchcase(p, w)]
            if not hits and not re.search(r"[*?]", w):
                hits = [w]
            for p in hits:
                for c in loskets:
                    configs.setdefault(p, {}).update(losket_values(c))


def needs_name(mod):
    """Nom d'un dossier de GameData tel que ModuleManager le connait."""
    return re.sub(r"\s", "", mod)


def losket_patch_path(patches_dir, mod):
    """Fichier de Losket qui regle ce mod : celui qui existe deja (il porte
    NEEDS[mod]), sinon losket-<mod>.cfg."""
    needle = "NEEDS[" + needs_name(mod) + "]"
    for path in sorted(cfg_files(patches_dir)):
        text = read_text(path)
        if needle in text and "LOSKET" in text:
            return path
    slug = re.sub(r"[^a-z0-9]+", "-", mod.lower()).strip("-")
    return os.path.join(patches_dir, "losket-" + slug + ".cfg")


def load_losket_patch(path, names):
    configs = {}
    if os.path.isfile(path):
        apply_patches(parse_cfg(read_text(path)).nodes, names, configs)
    return configs


# --- Ecriture ---------------------------------------------------------------

def clean_config(cfg):
    """Sans les cles vides, et sans celles du bouclier hors preregle Tuiles."""
    out = {k: v for k, v in cfg.items() if v not in (None, "")}
    if out.get("preset") != "Tiles":
        out.pop("tileShield", None)
        out.pop("metalParts", None)
    return out


def export_text(mod, parts, configs, for_losket):
    """Le patch ModuleManager. for_losket : fichier livre avec Losket (ne
    s'applique que si le mod est la, et laisse la main aux valeurs du mod) ;
    sinon fichier a poser dans le mod (ne s'applique que si Losket est la)."""
    if for_losket:
        suffix, op = ":NEEDS[%s]:FOR[Losket]" % needs_name(mod), "&"
        intro = ["// Losket : config automatique des pieces de %s." % mod,
                 "// Fait avec Tools/part_presets.py ; le rouvrir la-dedans pour le modifier.",
                 "//",
                 "// Livre avec Losket. Les valeurs sont posees avec & : si le mod donne",
                 "// deja un noeud LOSKET a une piece, les siennes sont gardees."]
    else:
        suffix, op = ":NEEDS[Losket]", "%"
        intro = ["// Losket: automatic part configs for %s." % mod,
                 "// Place anywhere in the %s folder. Does nothing without Losket." % mod]
    lines = list(intro)
    titles = {p.name: p.title for p in parts}
    order = [p.name for p in parts]
    order += sorted(n for n in configs if n not in titles)
    for name in order:
        cfg = clean_config(configs.get(name) or {})
        if not cfg:
            continue
        keys = [k for k in KEY_ORDER if k in cfg] + [k for k in cfg if k not in KEY_ORDER]
        lines += ["", "// " + titles.get(name, "(not in the install read)"),
                  "@PART[%s]%s" % (re.sub(r"\s", "?", name), suffix), "{", "\t%LOSKET", "\t{"]
        lines += ["\t\t%s%s = %s" % (op, k, cfg[k]) for k in keys]
        lines += ["\t}", "}"]
    return "\n".join(lines) + "\n"


# --- Vignettes de KSP -------------------------------------------------------

def find_thumb(ksp, mod, part_name):
    """Vignette rangee par KSP, None si le jeu ne l'a jamais faite. KSP
    remplace _ par . dans les noms de pieces."""
    wanted = part_name.replace("_", ".").lower() + "_icon.png"
    folders = [os.path.join(ksp, "@thumbs", "Parts")]
    for base, dirs, _ in os.walk(os.path.join(ksp, "GameData", mod)):
        if "@thumbs" in dirs:
            folders.insert(0, os.path.join(base, "@thumbs"))
    for folder in folders:
        if os.path.isdir(folder):
            for f in os.listdir(folder):
                if f.lower() == wanted:
                    return os.path.join(folder, f)
    return None


# --- Modeles .mu ------------------------------------------------------------

class MuReader:
    """Ce qu'il faut d'un .mu pour le dessiner : maillages, transformations,
    texture principale. Le reste est lu pour avancer dans le fichier."""

    def __init__(self, path):
        with open(path, "rb") as f:
            self.d = f.read()
        self.p = 0
        self.materials, self.textures = [], []
        magic, self.version = self.ints(2)
        if magic != 76543:
            raise ValueError("pas un .mu : " + path)
        self.string()
        self.root = self.obj()

    def ints(self, n):
        v = struct.unpack_from("<%di" % n, self.d, self.p)
        self.p += 4 * n
        return v

    def int(self):
        return self.ints(1)[0]

    def floats(self, n):
        v = struct.unpack_from("<%df" % n, self.d, self.p)
        self.p += 4 * n
        return v

    def array(self, dtype, count, width):
        a = np.frombuffer(self.d, dtype, count * width, self.p)
        self.p += a.nbytes
        return a.reshape(count, width)

    def string(self):
        n = shift = 0
        while True:
            b = self.d[self.p]
            self.p += 1
            n |= (b & 127) << shift
            shift += 7
            if b < 128:
                break
        s = self.d[self.p:self.p + n].decode("utf-8", "replace")
        self.p += n
        return s

    def obj(self):
        o = {"name": self.string(), "pos": self.floats(3), "rot": self.floats(4),
             "scale": self.floats(3), "kids": [], "mesh": None, "mats": None, "tag": ""}
        while self.p < len(self.d):
            t = self.int()
            if t == 0:
                o["kids"].append(self.obj())
            elif t == 1:
                break
            elif t == 2:
                self.animation()
            elif t in (3, 25):
                self.p += 2 if t == 25 else 1
                self.mesh()
            elif t in (4, 26):
                self.p += 16 + (t == 26)
            elif t in (5, 27):
                self.p += 24 + (t == 27)
            elif t in (6, 28):
                self.p += 24 + (t == 28)
            elif t == 7:
                o["mesh"] = self.mesh()
            elif t == 8:
                self.p += 2 if self.version > 0 else 0
                o["mats"] = self.ints(self.int())
            elif t == 9:
                o["mats"] = self.ints(self.int())
                self.p += 24 + 4 + 1
                for _ in range(self.int()):
                    self.string()
                o["mesh"] = self.mesh()
            elif t == 10:
                self.materials = [self.material() for _ in range(self.int())]
            elif t == 12:
                self.textures = [(self.string(), self.int())[0] for _ in range(self.int())]
            elif t == 23:
                self.p += 4 + 8 + 16 + 4 + (4 if self.version > 1 else 0)
            elif t == 24:
                o["tag"] = self.string()
                self.int()
            elif t == 29:
                self.p += 12 + 12 + 12 + 20 + 20
            elif t == 30:
                self.p += 4 + 16 + 4 + 1 + 16
            elif t == 31:
                self.p += 1 + 4 + 12 + 8 + 4 + 16 + 1 + 8 + 8 + 8 + 36 + 12 + 2
                self.p += 80 + 24 + 4 + 24 + 4 + 3 + 12 + 4 + 12
            else:
                raise ValueError("entree .mu inconnue : %d" % t)
        return o

    def mesh(self):
        if self.int() != 13:
            raise ValueError("maillage .mu attendu")
        n, _ = self.ints(2)
        m = {"v": np.zeros((0, 3), "<f4"), "uv": None, "tris": []}
        while True:
            t = self.int()
            if t == 22:
                return m
            if t == 14:
                m["v"] = self.array("<f4", n, 3)
            elif t == 15:
                m["uv"] = self.array("<f4", n, 2)
            elif t == 16:
                self.p += 8 * n
            elif t == 17:
                self.p += 12 * n
            elif t == 18:
                self.p += 16 * n
            elif t == 19:
                m["tris"].append(self.array("<i4", self.int() // 3, 3))
            elif t == 20:
                self.p += 32 * n
            elif t == 21:
                n_poses = self.int()
                self.p += 64 * n_poses
            elif t == 32:
                self.p += 4 * n
            else:
                raise ValueError("donnee de maillage inconnue : %d" % t)

    def animation(self):
        for _ in range(self.int()):
            self.string()
            self.p += 28
            for _ in range(self.int()):
                self.string()
                self.string()
                self.p += 12
                keys = self.int()
                self.p += 20 * keys
        self.string()
        self.p += 1

    def tex(self):
        return self.int(), self.floats(2), self.floats(2)

    def material(self):
        m = {"shader": "", "main": None, "color": (1, 1, 1, 1)}
        self.string()
        if self.version >= 4:
            m["shader"] = self.string()
            for _ in range(self.int()):
                key, kind = self.string(), self.int()
                if kind == 4:
                    t = self.tex()
                    if key == "_MainTex":
                        m["main"] = t
                else:
                    v = self.floats(4 if kind < 2 else 1)
                    if key == "_Color":
                        m["color"] = v
            return m
        # Anciens .mu : proprietes fixes selon le shader. t = texture.
        layouts = {1: "t", 2: "t5", 3: "tt", 4: "tt5", 5: "tt4", 6: "t5t4", 7: "tt5t4",
                   8: "t1", 9: "tt1", 10: "t", 11: "t6", 12: "t4", 13: "t4",
                   14: "t5", 15: "t5", 16: "ttt5"}
        kind = self.int()
        m["shader"] = "KSP/Alpha" if kind in (8, 9, 10, 11, 12) else ""
        for c in layouts[kind]:
            if c == "t":
                t = self.tex()
                m["main"] = m["main"] or t
            else:
                self.floats(int(c))
        return m


def quat_matrix(q):
    x, y, z, w = q
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def euler_matrix(deg):
    """Quaternion.Euler d'Unity : Z, puis X, puis Y."""
    x, y, z = np.radians(deg)
    cx, sx, cy, sy, cz, sz = (np.cos(x), np.sin(x), np.cos(y), np.sin(y), np.cos(z), np.sin(z))
    rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return ry @ rx @ rz


def load_texture(folder, name, side=512):
    """Texture reduite (H, L, 4) dont la ligne 0 est v = 0, None si absente.
    Pour un .dds, on saute directement au mip utile."""
    base = os.path.join(folder, os.path.splitext(name)[0])
    for ext in (".dds", ".png", ".tga", ".jpg", ".truecolor", ".mbm"):
        path = base + ext
        if not os.path.isfile(path) or ext == ".mbm":
            continue
        with open(path, "rb") as f:
            data = f.read()
        if data[:4] != b"DDS ":
            img = Image.open(io.BytesIO(data)).convert("RGBA")
            img.thumbnail((side, side))
            return np.asarray(img.transpose(Image.FLIP_TOP_BOTTOM))
        h, w = struct.unpack_from("<2I", data, 12)
        mips, code = struct.unpack_from("<I", data, 28)[0], data[84:88]
        off = 148 if code == b"DX10" else 128
        if code in (b"DXT1", b"DXT5", b"DX10"):
            block = 8 if code == b"DXT1" else 16
            start = off
            while mips > 1 and max(w, h) > side:
                start += max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * block
                w, h, mips = max(1, w // 2), max(1, h // 2), mips - 1
            head = bytearray(data[:off])
            struct.pack_into("<2I", head, 12, h, w)
            struct.pack_into("<I", head, 28, 1)
            data = bytes(head) + data[start:]
        img = Image.open(io.BytesIO(data)).convert("RGBA")
        img.thumbnail((side, side))
        # KSP lit les .dds tels quels : leur premiere ligne est v = 0.
        return np.asarray(img)
    return None


def hidden_transforms(part):
    """Objets que la version par defaut de la piece cache (B9PartSwitch et
    variantes stock) : sans ca, toutes les versions se superposent."""
    hidden = set()
    for m in part.children("MODULE"):
        if m.get("name") == "ModuleB9PartSwitch":
            subs = m.children("SUBTYPE")
            if subs:
                def prio(s):
                    try:
                        return float(s.get("defaultSubtypePriority", 0))
                    except ValueError:
                        return 0.0
                default = max(subs, key=prio)
                every = {t for s in subs for t in s.all("transform")}
                hidden |= every - set(default.all("transform"))
                # Certains mods cachent en reduisant l'objet a presque rien.
                for t in default.children("TRANSFORM"):
                    try:
                        if float((t.get("scaleOffset") or "1").split(",")[0]) < 0.05:
                            hidden.add(t.get("name"))
                    except ValueError:
                        pass
        elif m.get("name") == "ModulePartVariants":
            variants = m.children("VARIANT")
            base = m.get("baseVariant")
            chosen = next((v for v in variants if v.get("name") == base), None) or \
                (variants[0] if variants else None)
            for g in (chosen.children("GAMEOBJECTS") if chosen else []):
                hidden |= {k for k, v in g.values if v.lower() == "false"}
    return hidden


def vec(text, default):
    try:
        v = [float(x) for x in re.split(r"[,\s]+", text.strip()) if x]
        return np.array(v * 3 if len(v) == 1 else v[:3])
    except (AttributeError, ValueError):
        return np.array(default, float)


def load_model(ksp, part):
    """Surfaces d'une piece : [(triangles (n,3,3), uv (n,3,2), texture, couleur)]."""
    gamedata = os.path.join(ksp, "GameData")
    sources = []
    for m in part.node.children("MODEL"):
        if m.get("model"):
            swaps = {}
            for t in m.all("texture"):
                bits = [x.strip() for x in t.split(",")]
                if len(bits) > 1:
                    swaps[bits[0].lower()] = os.path.join(gamedata, bits[1])
            sources.append((os.path.join(gamedata, m.get("model") + ".mu"), swaps,
                            vec(m.get("position"), (0, 0, 0)), vec(m.get("rotation"), (0, 0, 0)),
                            vec(m.get("scale"), (1, 1, 1))))
    if not sources:
        folder = os.path.dirname(part.path)
        mesh = part.node.get("mesh")
        mus = [f for f in sorted(os.listdir(folder)) if f.lower().endswith(".mu")]
        if mesh and os.path.splitext(mesh)[0] + ".mu" in mus:
            mus = [os.path.splitext(mesh)[0] + ".mu"]
        if mus:
            sources.append((os.path.join(folder, mus[0]), {}, np.zeros(3), np.zeros(3), np.ones(3)))
    hidden = hidden_transforms(part.node)
    surfaces = []
    for path, swaps, pos, rot, scale in sources:
        if not os.path.isfile(path):
            continue
        mu = MuReader(path)
        cache = {}

        def texture(mat):
            if not mat or not mat["main"] or not 0 <= mat["main"][0] < len(mu.textures):
                return None
            name = mu.textures[mat["main"][0]]
            if name not in cache:
                swap = swaps.get(os.path.splitext(name)[0].lower())
                cache[name] = load_texture(os.path.dirname(swap), os.path.basename(swap)) if swap \
                    else load_texture(os.path.dirname(path), name)
            return cache[name]

        def walk(o, mat, offset, top):
            if o["name"] in hidden or o["tag"] == "Icon_Hidden":
                return
            if not top:
                offset = offset + mat @ np.array(o["pos"])
                mat = mat @ quat_matrix(o["rot"]) @ np.diag(o["scale"])
            mesh = o["mesh"]
            if mesh is not None and o["mats"]:
                v = mesh["v"] @ mat.T + offset
                for i, tris in enumerate(mesh["tris"]):
                    if not len(tris):
                        continue
                    mi = o["mats"][min(i, len(o["mats"]) - 1)]
                    m = mu.materials[mi] if 0 <= mi < len(mu.materials) else None
                    shader = m["shader"] if m else ""
                    if "Particle" in shader:
                        continue
                    uv = None
                    if mesh["uv"] is not None and m and m["main"]:
                        uv = mesh["uv"][tris] * np.array(m["main"][1]) + np.array(m["main"][2])
                    if np.linalg.det(mat) < 0:
                        tris = tris[:, ::-1]
                        uv = uv[:, ::-1] if uv is not None else None
                    see_through = any(w in shader for w in ("Alpha", "Translucent", "Cutoff"))
                    surfaces.append((v[tris], uv, texture(m), see_through))
            for k in o["kids"]:
                walk(k, mat, offset, False)

        walk(mu.root, euler_matrix(rot) @ np.diag(scale), pos, True)
    return surfaces


def render(surfaces, yaw=30.0, pitch=15.0, size=360, background=(58, 62, 68)):
    """Dessin des surfaces, tampon de profondeur en numpy. yaw et pitch en
    degres : d'ou l'on regarde."""
    out = np.empty((size, size, 3), np.uint8)
    out[:] = background
    if not surfaces:
        return Image.fromarray(out)
    a, b = np.radians([yaw, pitch])
    # Repere d'Unity (main gauche) : droite, haut, avant de la camera.
    right = np.array([np.cos(a), 0, -np.sin(a)])
    fwd = np.array([np.sin(a) * np.cos(b), -np.sin(b), np.cos(a) * np.cos(b)])
    up = np.cross(fwd, right)
    axes = np.stack([right, up, fwd])
    views = [s[0] @ axes.T for s in surfaces]
    points = np.concatenate([v.reshape(-1, 3) for v in views])
    low, high = points.min(0), points.max(0)
    zoom = size * 0.94 / max(high[0] - low[0], high[1] - low[1], 1e-6)
    centre = (low + high) / 2
    light = np.array([-0.45, 0.55, -0.7])
    light /= np.linalg.norm(light)
    depth = np.full(size * size, np.inf)
    flat = out.reshape(-1, 3)
    for (_, uv, tex, see_through), v in zip(surfaces, views):
        x = (v[:, :, 0] - centre[0]) * zoom + size / 2
        y = size / 2 - (v[:, :, 1] - centre[1]) * zoom
        z = v[:, :, 2]
        area = (x[:, 1] - x[:, 0]) * (y[:, 2] - y[:, 0]) - (x[:, 2] - x[:, 0]) * (y[:, 1] - y[:, 0])
        # Faces avant d'Unity : sens horaire a l'ecran, donc aire > 0, y en bas.
        x0 = np.clip(np.ceil(x.min(1) - 0.5), 0, size).astype(int)
        x1 = np.clip(np.floor(x.max(1) - 0.5) + 1, 0, size).astype(int)
        y0 = np.clip(np.ceil(y.min(1) - 0.5), 0, size).astype(int)
        y1 = np.clip(np.floor(y.max(1) - 0.5) + 1, 0, size).astype(int)
        count = np.maximum(x1 - x0, 0) * np.maximum(y1 - y0, 0)
        keep = np.flatnonzero((area > 1e-9) & (count > 0))
        if not len(keep):
            continue
        normal = np.cross(v[:, 1] - v[:, 0], v[:, 2] - v[:, 0])
        normal /= np.linalg.norm(normal, axis=1, keepdims=True) + 1e-12
        shade = 0.4 + 0.75 * np.abs(normal @ light)
        # Par paquets, pour que les grandes faces ne remplissent pas la memoire.
        packs = np.split(keep, np.flatnonzero(np.diff(np.cumsum(count[keep]) // 2000000)) + 1)
        for k in packs:
            n = count[k]
            t = np.repeat(k, n)
            i = np.arange(n.sum()) - np.repeat(np.cumsum(n) - n, n)
            w = (x1 - x0)[t]
            px, py = x0[t] + i % w, y0[t] + i // w
            cx, cy = px + 0.5, py + 0.5
            b1 = ((cx - x[t, 0]) * (y[t, 2] - y[t, 0]) - (x[t, 2] - x[t, 0]) * (cy - y[t, 0])) / area[t]
            b2 = ((x[t, 1] - x[t, 0]) * (cy - y[t, 0]) - (cx - x[t, 0]) * (y[t, 1] - y[t, 0])) / area[t]
            b0 = 1 - b1 - b2
            ok = (b0 >= -1e-6) & (b1 >= -1e-6) & (b2 >= -1e-6)
            t, px, py, b0, b1, b2 = t[ok], px[ok], py[ok], b0[ok], b1[ok], b2[ok]
            pz = b0 * z[t, 0] + b1 * z[t, 1] + b2 * z[t, 2]
            if tex is not None and uv is not None:
                q = b0[:, None] * uv[t, 0] + b1[:, None] * uv[t, 1] + b2[:, None] * uv[t, 2]
                q = np.nan_to_num(q)
                th, tw = tex.shape[:2]
                c = tex[(q[:, 1] * th).astype(int) % th, (q[:, 0] * tw).astype(int) % tw]
                if see_through:
                    solid = c[:, 3] > 90
                    t, px, py, pz, c = t[solid], px[solid], py[solid], pz[solid], c[solid]
                c = c[:, :3].astype(float)
            else:
                c = np.full((len(t), 3), 170.0)
            c = np.minimum(c * shade[t][:, None], 255)
            at = py * size + px
            near = pz < depth[at]
            at, pz, c = at[near], pz[near], c[near]
            order = np.argsort(-pz, kind="stable")  # le plus proche ecrit en dernier
            depth[at[order]] = pz[order]
            flat[at[order]] = c[order]
    return Image.fromarray(out)
