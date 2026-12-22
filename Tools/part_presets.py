"""Choix des preregles Losket piece par piece, pour un mod de pieces.

    python Tools/part_presets.py [dossier de KSP]

On choisit un mod de l'install, on regle ses pieces une a une (ou plusieurs a
la fois), puis on exporte :
  - "Exporter pour le mod" : un fichier a poser dans le dossier du mod ;
  - "Enregistrer dans Losket" : GameData/Losket/Patches/ de ce depot, donc livre
    avec Losket.

Les reglages deja ecrits, dans Losket ou dans le mod, sont relus a l'ouverture.
Demande Python 3, numpy et Pillow ; l'install de KSP est seulement lue.

Clavier, dans la liste : fleches pour changer de piece, 0 = aucun preregle,
1 a 6 = les preregles. Souris, sur l'apercu : glisser pour tourner la piece.
"""
import json
import os
import re
import sys
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk

from PIL import Image, ImageTk

import ksp_parts as kp

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PATCHES = os.path.join(REPO, "GameData", "Losket", "Patches")
STATE = os.path.join(os.path.expanduser("~"), ".losket_part_presets.json")
STEAM = r"C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program"

NONE = "(rien)"
PRESET_LABELS = [("", "Aucun (preregle des nouvelles pieces)"), ("Soot", "Suie"),
                 ("SootGrey", "Suie grise"), ("Natural", "Naturel"), ("Metal", "Metal"),
                 ("Tiles", "Tuiles"), ("Streaks", "Trainees")]
VIEW = 380
THUMB = 180


def is_ksp(path):
    return bool(path) and os.path.isdir(os.path.join(path, "GameData"))


def find_ksp():
    """Dossier donne en argument, sinon le dernier utilise, sinon Steam, sinon
    celui de LocalSettings.props."""
    tries = sys.argv[1:2]
    try:
        with open(STATE, encoding="utf-8") as f:
            tries.append(json.load(f).get("ksp"))
    except (OSError, ValueError):
        pass
    tries.append(STEAM)
    try:
        m = re.search("<KSPRoot>(.+?)</KSPRoot>",
                      kp.read_text(os.path.join(REPO, "LocalSettings.props")))
        tries.append(m and m.group(1))
    except OSError:
        pass
    return next((t for t in tries if is_ksp(t)), None)


class App:
    def __init__(self, root):
        self.root = root
        self.ksp = None
        self.mod = None
        self.parts = []
        self.configs = {}
        self.dirty = False
        self.filling = False
        self.surfaces = None
        self.job = 0
        self.yaw, self.pitch = 30.0, 12.0
        root.title("Losket : preregles par piece")
        root.geometry("1180x790")
        root.protocol("WM_DELETE_WINDOW", self.quit)

        top = ttk.Frame(root, padding=6)
        top.pack(fill="x")
        ttk.Label(top, text="Mod :").pack(side="left")
        self.mod_box = ttk.Combobox(top, state="readonly", width=34)
        self.mod_box.pack(side="left", padx=4)
        self.mod_box.bind("<<ComboboxSelected>>", lambda e: self.pick_mod())
        ttk.Label(top, text="Filtre :").pack(side="left", padx=(12, 0))
        self.filter = tk.StringVar()
        self.filter.trace_add("write", lambda *a: self.fill_list())
        ttk.Entry(top, textvariable=self.filter, width=22).pack(side="left", padx=4)
        ttk.Button(top, text="Dossier KSP...", command=self.pick_ksp).pack(side="right")
        self.ksp_label = ttk.Label(top, foreground="#666")
        self.ksp_label.pack(side="right", padx=6)

        bottom = ttk.Frame(root, padding=6)
        bottom.pack(fill="x", side="bottom")
        self.status = ttk.Label(bottom)
        self.status.pack(side="left")
        ttk.Button(bottom, text="Enregistrer dans Losket", command=self.save_losket).pack(side="right")
        ttk.Button(bottom, text="Exporter pour le mod...", command=self.save_mod).pack(side="right", padx=6)

        middle = ttk.Frame(root, padding=(6, 0))
        middle.pack(fill="both", expand=True)
        left = ttk.Frame(middle)
        left.pack(side="left", fill="both", expand=True)
        self.tree = ttk.Treeview(left, columns=("title", "preset"), selectmode="extended")
        for col, text, width in (("#0", "Piece", 250), ("title", "Titre", 250), ("preset", "Reglage", 150)):
            self.tree.heading(col, text=text)
            self.tree.column(col, width=width)
        bar = ttk.Scrollbar(left, command=self.tree.yview)
        self.tree.configure(yscrollcommand=bar.set)
        bar.pack(side="right", fill="y")
        self.tree.pack(fill="both", expand=True)
        self.tree.tag_configure("set", background="#dff0dc")
        self.tree.bind("<<TreeviewSelect>>", lambda e: self.show())
        for i, (key, _) in enumerate(PRESET_LABELS):
            self.tree.bind(str(i), lambda e, k=key: self.set_value("preset", k))
            self.tree.bind("<KP_%d>" % i, lambda e, k=key: self.set_value("preset", k))

        right = ttk.Frame(middle, padding=(8, 0))
        right.pack(side="right", fill="y")
        self.view = tk.Label(right, background="#3a3e44", cursor="fleur")
        self.view.pack()
        self.view.bind("<Button-1>", self.grab)
        self.view.bind("<B1-Motion>", self.drag)
        self.blank = ImageTk.PhotoImage(Image.new("RGB", (VIEW, VIEW), (58, 62, 68)))
        self.view.configure(image=self.blank)

        row = ttk.Frame(right)
        row.pack(fill="x", pady=6)
        box = ttk.Frame(row)
        box.pack(side="left", anchor="n")
        self.values = {k: tk.StringVar() for k in kp.KEY_ORDER}
        for i, (key, label) in enumerate(PRESET_LABELS):
            ttk.Radiobutton(box, text="%d  %s" % (i, label), value=key, variable=self.values["preset"],
                            command=lambda: self.set_from("preset")).pack(anchor="w")
        self.choices = {}
        grid = ttk.Frame(box)
        grid.pack(anchor="w", pady=(6, 0))
        for i, (key, label, options) in enumerate((
                ("tileShield", "Bouclier", kp.SHIELDS),
                ("metalParts", "Parties sans tuiles en metal", ["true", "false"]),
                ("affectedBy", "Limiter a", kp.AFFECTED),
                ("exhaustHeat", "Echappement", kp.HEATS))):
            ttk.Label(grid, text=label).grid(row=i, column=0, sticky="w")
            c = ttk.Combobox(grid, state="readonly", width=9, values=[NONE] + options,
                             textvariable=self.values[key])
            c.grid(row=i, column=1, padx=4, pady=1)
            c.bind("<<ComboboxSelected>>", lambda e, k=key: self.set_from(k))
            self.choices[key] = c
        side = ttk.Frame(row)
        side.pack(side="right", anchor="n")
        ttk.Label(side, text="Vignette de KSP").pack()
        self.thumb = tk.Label(side, background="#3a3e44", foreground="#ccc")
        self.thumb.pack()

        self.set_ksp(find_ksp())

    # --- install et mod ---

    def pick_ksp(self):
        path = filedialog.askdirectory(title="Dossier de Kerbal Space Program", initialdir=self.ksp)
        if not path:
            return
        if not is_ksp(path):
            messagebox.showerror("Losket", "Pas de dossier GameData dans\n" + path)
        elif self.can_leave():
            self.set_ksp(path)

    def set_ksp(self, path):
        self.ksp, self.mod, self.parts, self.configs, self.dirty = path, None, [], {}, False
        self.ksp_label["text"] = path or "Install de KSP introuvable"
        self.mod_box.set("")
        self.mod_box["values"] = []
        self.fill_list()
        if not path:
            return
        try:
            with open(STATE, "w", encoding="utf-8") as f:
                json.dump({"ksp": path}, f)
        except OSError:
            pass
        self.say("Recherche des mods qui ajoutent des pieces...")
        self.background(lambda: kp.list_mods(path), self.got_mods, lambda: self.ksp == path)

    def got_mods(self, mods):
        self.mod_box["values"] = mods
        self.say("%d mods avec des pieces. Choisis-en un." % len(mods))

    def pick_mod(self):
        mod = self.mod_box.get()
        if mod == self.mod:
            return
        if not self.can_leave():
            self.mod_box.set(self.mod or "")
            return
        self.open_mod(mod)

    def open_mod(self, mod):
        self.mod = mod
        self.mod_box.set(mod)
        self.parts, from_mod = kp.load_mod(self.ksp, mod)
        self.patch = kp.losket_patch_path(PATCHES, mod)
        self.configs = kp.load_losket_patch(self.patch, [p.name for p in self.parts])
        # Comme en jeu : ce que le mod dit lui-meme passe devant Losket.
        for name, cfg in from_mod.items():
            self.configs.setdefault(name, {}).update(cfg)
        self.dirty = False
        self.filter.set("")
        self.fill_list()
        if self.parts:
            self.tree.selection_set(self.parts[0].name)
            self.tree.focus(self.parts[0].name)
            self.tree.focus_set()

    # --- liste ---

    def label(self, name):
        cfg = kp.clean_config(self.configs.get(name, {}))
        bits = [dict(PRESET_LABELS).get(cfg["preset"], cfg["preset"])] if "preset" in cfg else []
        bits += [str(v) for k, v in cfg.items() if k in ("tileShield", "affectedBy", "exhaustHeat")]
        extra = len([k for k in cfg if k not in kp.KEY_ORDER])
        return ", ".join(bits + (["+%d valeurs" % extra] if extra else []))

    def fill_list(self):
        self.tree.delete(*self.tree.get_children())
        words = self.filter.get().lower().split()
        for p in self.parts:
            if all(w in (p.name + " " + p.title + " " + p.category).lower() for w in words):
                self.tree.insert("", "end", iid=p.name, text=p.name)
                self.refresh(p)
        self.count()

    def refresh(self, p):
        text = self.label(p.name)
        self.tree.item(p.name, values=(p.title, text), tags=("set",) if text else ())

    def count(self):
        if self.mod:
            done = sum(1 for p in self.parts if self.label(p.name))
            self.say("%s : %d pieces, %d reglees%s" % (
                self.mod, len(self.parts), done, " (non enregistre)" if self.dirty else ""))

    # --- reglages ---

    def set_from(self, key):
        value = self.values[key].get()
        self.set_value(key, "" if value == NONE else value)

    def set_value(self, key, value):
        """Pose la valeur sur toutes les pieces selectionnees."""
        by_name = {p.name: p for p in self.parts}
        for name in self.tree.selection():
            cfg = self.configs.setdefault(name, {})
            if key == "preset" and value == "Tiles" and cfg.get("preset") != "Tiles":
                cfg.setdefault("tileShield", "Flight15")
                cfg.setdefault("metalParts", "true")
            if value:
                cfg[key] = value
            else:
                cfg.pop(key, None)
            self.dirty = True
            self.refresh(by_name[name])
        self.show_values()
        self.count()
        return "break"

    def show_values(self):
        """Reglages de la selection ; vide si les pieces n'ont pas le meme."""
        names = self.tree.selection()
        for key, var in self.values.items():
            found = {self.configs.get(n, {}).get(key, "") for n in names}
            value = found.pop() if len(found) == 1 else "?"
            var.set(value if key == "preset" else (value or NONE))
        tiles = self.values["preset"].get() == "Tiles"
        for key in ("tileShield", "metalParts"):
            self.choices[key]["state"] = "readonly" if tiles else "disabled"

    # --- apercu ---

    def current(self):
        names = self.tree.selection()
        focus = self.tree.focus()
        name = focus if focus in names else (names[0] if names else None)
        return next((p for p in self.parts if p.name == name), None)

    def show(self):
        self.show_values()
        part = self.current()
        self.job += 1
        job = self.job
        self.surfaces = None
        self.view.configure(image=self.blank)
        self.thumb.configure(image="", text="", width=1, height=1)
        if not part:
            return
        ksp, mod, yaw, pitch = self.ksp, self.mod, self.yaw, self.pitch

        def work():
            thumb = None
            path = kp.find_thumb(ksp, mod, part.name)
            if path:
                img = Image.open(path).convert("RGBA").resize((THUMB, THUMB))
                thumb = Image.new("RGBA", img.size, (58, 62, 68, 255))
                thumb.alpha_composite(img)
            try:
                surfaces = kp.load_model(ksp, part)
                return thumb, surfaces, kp.render(surfaces, yaw, pitch, VIEW), None
            except Exception as e:  # modele illisible : la vignette reste utile
                return thumb, None, None, e

        self.background(work, self.got_view, lambda: self.job == job)

    def got_view(self, result):
        thumb, self.surfaces, image, error = result
        if thumb:
            self.thumb_image = ImageTk.PhotoImage(thumb)
            self.thumb.configure(image=self.thumb_image, width=THUMB, height=THUMB)
        else:
            self.thumb.configure(text="(pas dans l'install)", width=20, height=3)
        if image:
            self.set_view(image)
        if error or not self.surfaces:
            self.say("Modele non dessine : %s" % (error or "aucun maillage trouve"))
        else:
            self.count()

    def set_view(self, image):
        self.view_image = ImageTk.PhotoImage(image)
        self.view.configure(image=self.view_image)

    def grab(self, event):
        self.held = event.x, event.y
        self.tree.focus_set()

    def drag(self, event):
        if not self.surfaces:
            return
        self.yaw += (event.x - self.held[0]) * 0.6
        self.pitch = max(-89, min(89, self.pitch + (event.y - self.held[1]) * 0.6))
        self.held = event.x, event.y
        # Un seul dessin par passage au repos, meme si la souris va plus vite.
        if not getattr(self, "redraw", None):
            self.redraw = self.root.after_idle(self.turn)

    def turn(self):
        self.redraw = None
        if self.surfaces:
            self.set_view(kp.render(self.surfaces, self.yaw, self.pitch, VIEW))

    # --- export ---

    def save_mod(self):
        if not self.mod:
            return
        path = filedialog.asksaveasfilename(
            title="Fichier a poser dans le mod", defaultextension=".cfg",
            initialfile="Losket_%s.cfg" % kp.needs_name(self.mod), filetypes=[("Config KSP", "*.cfg")])
        if path:
            self.write(path, False)

    def save_losket(self):
        if not self.mod:
            return
        if os.path.exists(self.patch) and not messagebox.askyesno(
                "Losket", "Remplacer ce fichier ?\n" + self.patch):
            return
        self.write(self.patch, True)

    def write(self, path, for_losket):
        text = kp.export_text(self.mod, self.parts, self.configs, for_losket)
        try:
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
        except OSError as e:
            messagebox.showerror("Losket", str(e))
            return
        self.dirty = False
        self.count()
        self.say("Ecrit : " + path)

    # --- divers ---

    def background(self, work, done, still_wanted):
        """work() dans un fil, done(resultat) dans l'interface."""
        box = []

        def run():
            try:
                box.append((work(), None))
            except Exception as e:
                box.append((None, e))

        def poll():
            if not still_wanted():
                return
            if not box:
                self.root.after(30, poll)
            elif box[0][1]:
                self.say("Erreur : %s" % box[0][1])
            else:
                done(box[0][0])

        threading.Thread(target=run, daemon=True).start()
        self.root.after(10, poll)

    def say(self, text):
        self.status["text"] = text

    def can_leave(self):
        return not self.dirty or messagebox.askyesno(
            "Losket", "Des reglages ne sont pas enregistres. Les abandonner ?")

    def quit(self):
        if self.can_leave():
            self.root.destroy()


if __name__ == "__main__":
    window = tk.Tk()
    App(window)
    window.mainloop()
