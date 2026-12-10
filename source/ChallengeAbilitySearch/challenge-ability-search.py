"""Search the challenge ability thresholds shipped with AI Mogul."""

import json
import tkinter as tk
from pathlib import Path
from tkinter import font, ttk


ABILITY_NAMES = (
    "Mathematics & logic", "Programming & computing", "Science & engineering",
    "Medicine & life science", "Law & social science", "Business & finance",
    "Language & humanities", "Vision & multimodal", "Agents & real work",
)
MODS_FOLDER = Path(__file__).resolve().parent.parent
SNAPSHOT_FOLDER = MODS_FOLDER / "MarketAdvisor" / "live"
NEED_POWER = 3.0  # AI Mogul ReliabilityRules.needPower


def combined_ability(raw_abilities, needs):
    """Combine raw abilities with the stage's requirement weights."""
    reference = sum(weight ** (NEED_POWER + 1) for weight in needs.values())
    shortfall = sum(
        weight * max(raw_abilities[ability] / weight, 1e-6) ** -NEED_POWER
        for ability, weight in needs.items()
    )
    return (reference / shortfall) ** (1 / NEED_POWER)


def load_model_snapshot(folder):
    snapshots = sorted(folder.glob("*.json"), key=lambda path: path.stat().st_mtime, reverse=True)
    for path in snapshots:
        try:
            snapshot = json.loads(path.read_bytes())
        except (OSError, ValueError):
            continue
        player_id = snapshot.get("PlayerId")
        if snapshot.get("State") != "Live" or not player_id:
            continue
        models = [
            model for model in snapshot.get("Models", [])
            if model.get("CompanyId") == player_id
            and model.get("Kind") == 0
            and len(model.get("Abilities") or []) == len(ABILITY_NAMES)
        ]
        name = snapshot.get("PlayerName", "")
        date = snapshot.get("Date", "")
        return sorted(models, key=lambda model: model["Name"].casefold()), f"{name} · {date}"
    return [], ""


class ChallengeSearch(ttk.Frame):
    def __init__(self, master, challenges, snapshot_folder=SNAPSHOT_FOLDER):
        super().__init__(master, padding=14)
        self.challenges = challenges
        self.matches = []
        self.models = []
        self.snapshot_folder = snapshot_folder
        self.query = tk.StringVar()
        self.count = tk.StringVar()
        self.snapshot_note = tk.StringVar()

        self.columnconfigure(0, minsize=250, weight=2)
        self.columnconfigure(1, minsize=360, weight=3)
        self.rowconfigure(3, weight=1)

        ttk.Label(self, text="Find a challenge").grid(row=0, column=0, sticky="w")
        search = ttk.Entry(self, textvariable=self.query)
        search.grid(row=1, column=0, columnspan=2, sticky="ew", pady=(4, 8))
        ttk.Label(self, textvariable=self.count).grid(row=2, column=0, sticky="w", pady=(0, 4))
        ttk.Label(self, text="Stage requirements").grid(row=2, column=1, sticky="w", padx=(14, 0), pady=(0, 4))

        results = ttk.Frame(self)
        results.grid(row=3, column=0, sticky="nsew")
        results.columnconfigure(0, weight=1)
        results.rowconfigure(0, weight=1)
        self.listbox = tk.Listbox(results, exportselection=False, activestyle="none", width=32)
        self.listbox.grid(row=0, column=0, sticky="nsew")
        scrollbar = ttk.Scrollbar(results, orient="vertical", command=self.listbox.yview)
        scrollbar.grid(row=0, column=1, sticky="ns")
        self.listbox.configure(yscrollcommand=scrollbar.set)

        detail = ttk.Frame(self)
        detail.grid(row=3, column=1, sticky="nsew", padx=(14, 0))
        detail.columnconfigure(0, weight=1)
        detail.rowconfigure(0, weight=1)
        self.details = tk.Text(detail, wrap="word", width=43, padx=12, pady=10, font="TkTextFont")
        self.details.grid(row=0, column=0, sticky="nsew")
        scrollbar = ttk.Scrollbar(detail, orient="vertical", command=self.details.yview)
        scrollbar.grid(row=0, column=1, sticky="ns")
        self.details.configure(yscrollcommand=scrollbar.set)
        self.bold = font.nametofont("TkTextFont").copy()
        self.bold.configure(weight="bold")
        self.details.tag_configure("heading", font=self.bold)

        comparison = ttk.Frame(self)
        comparison.grid(row=4, column=0, columnspan=2, sticky="ew", pady=(8, 0))
        comparison.columnconfigure(1, weight=1)
        ttk.Label(comparison, text="Compare model").grid(row=0, column=0, padx=(0, 8))
        self.model_select = ttk.Combobox(comparison, state="readonly")
        self.model_select.grid(row=0, column=1, sticky="ew")
        ttk.Button(comparison, text="Refresh models", command=self.refresh_models).grid(
            row=0, column=2, padx=(8, 0)
        )
        ttk.Label(comparison, textvariable=self.snapshot_note).grid(
            row=1, column=0, columnspan=3, sticky="w", pady=(4, 0)
        )

        self.listbox.bind("<<ListboxSelect>>", self.show_selection)
        self.model_select.bind("<<ComboboxSelected>>", self.show_selection)
        search.bind("<Down>", lambda _event: self.listbox.focus_set())
        self.query.trace_add("write", self.filter_challenges)
        self.refresh_models()
        self.filter_challenges()
        search.focus_set()

    def refresh_models(self):
        previous = self.model_select.current()
        previous_id = self.models[previous - 1]["Id"] if previous > 0 else None
        self.models, label = load_model_snapshot(self.snapshot_folder)
        choices = ["None"]
        choices.extend(
            f'{model["Name"]} · {model["ParametersB"]:,.2f}'.rstrip("0").rstrip(".") + "B"
            for model in self.models
        )
        self.model_select.configure(values=choices)
        index = next((i for i, model in enumerate(self.models, 1) if model["Id"] == previous_id), 0)
        self.model_select.current(index)
        self.snapshot_note.set(
            f"{label} · Raw ability before deployment adjustments."
            if self.models else "No language models found. Load a game with MarketAdvisor, then refresh."
        )
        self.show_selection()

    def filter_challenges(self, *_args):
        selected = self.listbox.curselection()
        previous = self.matches[selected[0]] if selected else None
        query = self.query.get().strip().casefold()
        self.matches = [item for item in self.challenges if query in item["name"].casefold()]
        self.listbox.delete(0, tk.END)
        for item in self.matches:
            self.listbox.insert(tk.END, item["name"])
        count = len(self.matches)
        self.count.set(f"{count} of {len(self.challenges)} challenges")
        if self.matches:
            index = self.matches.index(previous) if previous in self.matches else 0
            self.listbox.selection_set(index)
            self.listbox.activate(index)
            self.listbox.see(index)
        self.show_selection()

    def show_selection(self, _event=None):
        self.details.configure(state="normal")
        self.details.delete("1.0", tk.END)
        selected = self.listbox.curselection()
        if selected:
            challenge = self.matches[selected[0]]
            model_index = self.model_select.current()
            raw = dict(zip(ABILITY_NAMES, self.models[model_index - 1]["Abilities"])) if model_index > 0 else {}
            self.details.insert(tk.END, challenge["name"] + "\n\n", "heading")
            for stage in challenge["stages"]:
                score = f'{stage["threshold"]:,.4f}'.rstrip("0").rstrip(".")
                self.details.insert(tk.END, stage["name"] + "\n", "heading")
                self.details.insert(tk.END, f"Ability threshold  {score}\n")
                if raw:
                    combined = combined_ability(raw, stage["abilities"])
                    self.details.insert(tk.END, f"Raw combined ability  {combined:,.0f}\n")
                    for ability in stage["abilities"]:
                        self.details.insert(tk.END, f"{ability}  {raw[ability]:,.0f}\n")
                else:
                    self.details.insert(tk.END, "Abilities used  " + ", ".join(stage["abilities"]) + "\n")
                self.details.insert(tk.END, "\n")
        else:
            self.details.insert(tk.END, "No matching challenges.")
        self.details.configure(state="disabled")
        self.details.yview_moveto(0)


def load_challenges():
    relative = Path("AIMogul_Data/StreamingAssets/Data/game.json")
    path = next((parent / relative for parent in (MODS_FOLDER, *MODS_FOLDER.parents)
                 if (parent / relative).is_file()), None)
    if path is None:
        raise FileNotFoundError("Could not locate AI Mogul's game.json above Challenge Ability Search.")
    data = json.loads(path.read_bytes())

    def stage(name, threshold, needs):
        weights = {ability: weight for ability, weight in zip(data["abilityNamesEn"], needs) if weight}
        return {"name": name, "threshold": threshold, "abilities": weights}

    challenges = []
    for challenge in data["challenges"]:
        goal = challenge["minAbility"]
        stages = [stage(step["nameEn"], round(goal * step["abilityShare"], 8), step["needs"] or challenge["needs"])
                  for step in challenge["milestones"]]
        stages.append(stage(challenge["finalEn"], goal, challenge["needs"]))
        challenges.append({"name": challenge["nameEn"], "stages": stages})
    return sorted(challenges, key=lambda item: item["name"].casefold())


def main():
    root = tk.Tk()
    root.title("AI Mogul — Challenge Ability Search")
    root.geometry("960x630")
    root.minsize(660, 400)
    ChallengeSearch(root, load_challenges()).pack(fill="both", expand=True)
    root.mainloop()


if __name__ == "__main__":
    main()
