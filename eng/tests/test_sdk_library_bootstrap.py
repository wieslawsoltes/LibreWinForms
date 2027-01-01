"""LibreWinForms.Sdk generates the application bootstrap for applications only."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
DOTNET = shutil.which("dotnet") or "dotnet"
SDK = ROOT / "src/LibreWinForms.Sdk/Sdk"


class SdkLibraryBootstrapTests(unittest.TestCase):
    def bootstrap(self, extension: str, output_type: str, explicit: str | None = None) -> str:
        """Evaluates a project that uses the SDK and returns LibreWinFormsGenerateApplicationBootstrap."""
        choice = "" if explicit is None else (
            f"<LibreWinFormsGenerateApplicationBootstrap>{explicit}</LibreWinFormsGenerateApplicationBootstrap>")
        with tempfile.TemporaryDirectory(prefix="forms-bootstrap-") as directory:
            project = Path(directory) / f"Project.{extension}"
            project.write_text(
                f"""<Project>
  <Import Project="{SDK / 'Sdk.props'}" />
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>{output_type}</OutputType>
    <UseWindowsForms>true</UseWindowsForms>
    {choice}
  </PropertyGroup>
  <Import Project="{SDK / 'Sdk.targets'}" />
</Project>
""", encoding="utf-8")
            result = subprocess.run(
                [DOTNET, "msbuild", str(project), "-nologo",
                 "-getProperty:LibreWinFormsGenerateApplicationBootstrap",
                 "-getProperty:LibreWinFormsUseSystemWindowsForms"],
                capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            properties = json.loads(result.stdout)["Properties"]
            # The library still gets the Forms references.
            self.assertEqual(properties["LibreWinFormsUseSystemWindowsForms"], "true")
            return properties["LibreWinFormsGenerateApplicationBootstrap"]

    def test_application_gets_the_bootstrap(self):
        for extension in ("csproj", "vbproj", "fsproj"):
            for output_type in ("Exe", "WinExe"):
                with self.subTest(extension=extension, output_type=output_type):
                    self.assertEqual(self.bootstrap(extension, output_type), "true")

    def test_library_gets_no_bootstrap(self):
        for extension in ("csproj", "vbproj", "fsproj"):
            with self.subTest(extension=extension):
                self.assertEqual(self.bootstrap(extension, "Library"), "false")

    def test_explicit_choice_wins(self):
        self.assertEqual(self.bootstrap("csproj", "Library", explicit="true"), "true")
        self.assertEqual(self.bootstrap("csproj", "WinExe", explicit="false"), "false")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--dotnet", default=DOTNET)
    args, remaining = parser.parse_known_args()
    DOTNET = args.dotnet
    unittest.main(argv=[sys.argv[0]] + remaining)
