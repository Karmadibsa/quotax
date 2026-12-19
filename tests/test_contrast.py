"""Contraste WCAG des couleurs du thème (app/theme.xaml) pour chaque style de app/Looks.cs."""
from __future__ import annotations

import re
import unittest
from pathlib import Path

APP = Path(__file__).resolve().parent.parent / "app"


def parse_theme():
    text = (APP / "theme.xaml").read_text(encoding="utf-8")
    return dict(re.findall(r'<SolidColorBrush x:Key="(\w+)" Color="(#[0-9A-Fa-f]+)"', text))


def parse_looks():
    """Rend {clé: dict de couleurs} ; le verre ajoute ses couleurs communes."""
    src = (APP / "Looks.cs").read_text(encoding="utf-8")
    glass_base = re.search(r'Make\(key, label, "([^"]*?)" \+ surface\)', src).group(1)
    looks = {}
    for m in re.finditer(r'Make\("(\w+)", "[^"]*", ""', src):
        looks[m.group(1)] = {}
    m = re.search(r'Make\("white", "Blanc", "(.*?)"\s*\+\s*"(.*?)", true\)', src, re.S)
    looks["white"] = dict(p.split("=") for p in (m.group(1) + m.group(2)).split())
    for m in re.finditer(r'Glass\("(\w+)", "[^"]*", \d+, \d+, \d+, "([^"]*)"\)', src):
        colors = dict(p.split("=") for p in (glass_base + m.group(2)).split())
        looks[m.group(1)] = colors
    return looks


def rgb(value):
    h = value.lstrip("#")
    if len(h) == 8:  # ARGB : ignoré ici, les couleurs translucides ne se testent pas seules
        h = h[2:]
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4))


def luminance(value):
    def lin(c):
        return c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4
    r, g, b = (lin(c) for c in rgb(value))
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def ratio(a, b):
    la, lb = sorted((luminance(a), luminance(b)), reverse=True)
    return (la + 0.05) / (lb + 0.05)


TEXT = [("Ink", "Surface"), ("Ink", "Raised"), ("Muted", "Surface"), ("Muted", "Raised"),
        ("OnPrimary", "PrimaryFill"), ("Claude", "Surface"), ("Codex", "Surface"), ("Antigravity", "Surface")]
PARTS = [("Plenty", "Surface"), ("Low", "Surface"), ("Warn", "Surface"), ("Empty", "Surface"),
         ("Focus", "Surface"), ("Focus", "Raised"), ("Edge", "Surface"), ("PrimaryFill", "Surface")]


class ContrastTests(unittest.TestCase):
    def test_every_look(self):
        theme, looks = parse_theme(), parse_looks()
        self.assertEqual(set(looks), {"black", "white", "glass", "blue", "violet", "rose", "green"})
        failures = []
        for key, over in looks.items():
            colors = {**theme, **over}
            for pairs, minimum in ((TEXT, 4.5), (PARTS, 3.0)):
                for fg, bg in pairs:
                    r = ratio(colors[fg], colors[bg])
                    if r < minimum:
                        failures.append("%s: %s sur %s = %.2f (< %.1f)" % (key, fg, bg, r, minimum))
        self.assertEqual(failures, [], "\n".join(failures))


if __name__ == "__main__":
    unittest.main()
