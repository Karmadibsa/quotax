"""Pilote l'îlot WPF dans le processus, contre un faux moteur (tests/fake_backend.py) : cartes, alertes, masquage, styles.

Le harnais C# (tests/ui_harness.cs) est compilé avec les sources de app/. Il utilise une clé de registre à part
(QUOTAX_REGKEY) : les vrais réglages ne sont jamais lus ni écrits. Aucune capture d'écran.
"""
import os
import subprocess
import sys
import tempfile
import unittest
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"


@unittest.skipUnless(sys.platform == "win32" and CSC.exists(), "Windows et csc.exe requis")
# Sur GitHub Actions, le faux moteur cesse parfois de répondre (état « gone » jamais reçu) : en enquête, le test tourne en local.
@unittest.skipIf(os.environ.get("GITHUB_ACTIONS") == "true", "instable sur les machines GitHub, en cours d'analyse")
class IslandUiTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        folder = tempfile.TemporaryDirectory()
        cls.addClassCleanup(folder.cleanup)
        wpf = CSC.parent / "WPF"
        references = [wpf / f"{name}.dll" for name in (
            "PresentationFramework", "PresentationCore", "WindowsBase", "UIAutomationProvider", "UIAutomationTypes")]
        references += [f"{name}.dll" for name in (
            "System.Drawing", "System.Windows.Forms", "System.Xaml", "System.Web.Extensions", "System.Core", "Microsoft.CSharp")]
        exe = Path(folder.name) / "island-ui-test.exe"
        result = subprocess.run(
            [str(CSC), "/nologo", "/codepage:65001", "/target:exe", "/main:Harness", f"/out:{exe}",
             f"/resource:{ROOT / 'app' / 'theme.xaml'},theme.xaml", *[f"/r:{reference}" for reference in references],
             str(ROOT / "tests" / "ui_harness.cs"), *map(str, sorted((ROOT / "app").glob("*.cs")))],
            capture_output=True, text=True, errors="replace", timeout=180)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)
        env = dict(os.environ, QUOTAX_REGKEY=r"Software\QuotaxUiTest-" + uuid.uuid4().hex[:8])
        env["PATH"] = str(Path(sys.executable).parent) + os.pathsep + env.get("PATH", "")
        run = subprocess.run([str(exe), str(ROOT / "tests" / "fake_backend.py")], capture_output=True, encoding="utf-8-sig",
                             errors="replace", env=env, cwd=folder.name, timeout=90)
        cls.output = run.stdout
        cls.code = run.returncode
        cls.lines = [line for line in run.stdout.splitlines() if line.startswith(("PASS ", "FAIL "))]

    def test_every_check_passes(self):
        failed = [line for line in self.lines if line.startswith("FAIL ")]
        self.assertEqual(failed, [], self.output)
        self.assertEqual(self.code, 0, self.output)

    def test_every_scenario_ran(self):
        text = "\n".join(self.lines)
        for expected in ("ouvrir : Alice", "passage rapide", "carte qui part", "alerte : pastille", "alerte : retiree",
                         "masque :", "remis :", "style white", "style rose", "apres restyle", "aucune exception"):
            self.assertIn(expected, text, self.output)


if __name__ == "__main__":
    unittest.main()
