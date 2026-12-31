"""Evaluate LibreWinForms.Sdk targets for pluggable FerroUI backend selection and default preservation."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
DOTNET = shutil.which("dotnet") or "dotnet"


class FerroUiSdkTests(unittest.TestCase):
    def evaluate(self, targets=("_LibreWinFormsValidateCanonicalSdkConfiguration", "_LibreWinFormsGenerateApplicationBootstrap"), **changes):
        settings = dict(
            TargetFramework="net10.0",
            OutputType="WinExe",
            LibreWinFormsUseCanonicalRuntime="true",
            LibreWinFormsUsePortableFrameworkReferences="true",
            LibreWinFormsGenerateApplicationBootstrap="true",
            LibreWinFormsReferenceMode="Package",
            LibreWinFormsPackagedRuntimeTargetFramework="net10.0",
            LibreWinFormsVersion="1.2.3",
            LibreWinFormsCanonicalPackageVersion="1.2.3",
            LibreWinFormsProGpuBackendPackageVersion="1.2.3",
            LibreWinFormsFerroUiBackendPackageVersion="1.2.3",
            LibreWinFormsSourceRoot=str(ROOT) + "/",
        )
        settings.update(changes)
        with tempfile.TemporaryDirectory(prefix="forms-ferroui-sdk-") as directory:
            root = Path(directory)
            project = ET.Element("Project")
            properties = ET.SubElement(project, "PropertyGroup")
            settings["IntermediateOutputPath"] = str(root / "obj") + "/"
            for key, value in settings.items():
                if value is not None:
                    ET.SubElement(properties, key).text = value
            ET.SubElement(project, "Import", Project=str(ROOT / "src/LibreWinForms.Sdk/targets/LibreWinForms.Sdk.props"))
            ET.SubElement(project, "Import", Project=str(ROOT / "src/LibreWinForms.Sdk/targets/LibreWinForms.Sdk.targets"))
            path = root / "contract.proj"
            ET.ElementTree(project).write(path)
            result_file = root / "evaluation.json"
            cmd = [
                DOTNET,
                "msbuild",
                str(path),
                "-nologo",
                "-t:" + ";".join(targets),
                "-getItem:PackageReference,ProjectReference",
                "-getProperty:_LibreWinFormsValidateProGpuDrawingIdentity,LibreWinFormsPlatform,LibreWinFormsWindowBackend,LibreWinFormsRenderingBackend",
                "-getResultOutputFile:" + str(result_file),
            ]
            result = subprocess.run(cmd, capture_output=True, text=True)
            diagnostics = result.stdout + result.stderr
            data = json.loads(result_file.read_text(encoding="utf-8-sig")) if result.returncode == 0 and result_file.is_file() else None
            code_path = root / "obj/LibreWinForms.ApplicationBootstrap.g.cs"
            code = code_path.read_text(encoding="utf-8") if code_path.exists() else ""
            return result.returncode, diagnostics, data, code

    def test_default_sdk_configuration_preserves_silknet_progpu(self):
        rc, diag, data, code = self.evaluate()
        self.assertEqual(rc, 0, diag)
        pkg_ids = {item["Identity"] for item in data["Items"]["PackageReference"]}
        self.assertIn("LibreWinForms.ProGPU", pkg_ids)
        self.assertIn("LibreWinForms.System.Windows.Forms", pkg_ids)
        self.assertNotIn("LibreWinForms.FerroUI", pkg_ids)
        self.assertIn("ProGpuPlatform.Register();", code)
        self.assertNotIn("FerroPlatform.Register", code)
        self.assertEqual(data["Properties"]["_LibreWinFormsValidateProGpuDrawingIdentity"], "true")

    def test_ferroui_package_mode_selects_ferroui_and_generates_bootstrap(self):
        cases = [
            ("Auto", "Auto", "Auto", "Auto"),
            ("Headless", "Skia", "Headless", "Skia"),
            ("Wayland", "VelloGpu", "Wayland", "VelloGpu"),
            ("Win32", "Direct2D", "Win32", "Direct2D"),
            ("MacOS", "Quartz", "MacOS", "Quartz"),
            ("X11", "VelloCpu", "X11", "VelloCpu"),
            ("Vnc", "Headless", "Vnc", "SoftwareHeadless"),
            ("Browser", "ProGpu", "Browser", "ProGpu"),
            ("Browser", "ProGPU", "Browser", "ProGpu"),
            ("Browser", "ProGpuRust", "Browser", "ProGpuRust"),
            ("Browser", "ProGPURust", "Browser", "ProGpuRust"),
            ("LinuxFb", "SkiaGraphite", "LinuxFb", "SkiaGraphite"),
            ("Android", "SkiaGraphite", "Android", "SkiaGraphite"),
            ("IOS", "SkiaGraphite", "IOS", "SkiaGraphite"),
            ("Win32", "VelloHybrid", "Win32", "VelloHybrid"),
        ]
        for win, ren, exp_win, exp_ren in cases:
            with self.subTest(window=win, render=ren):
                rc, diag, data, code = self.evaluate(
                    LibreWinFormsPlatform="FerroUI",
                    LibreWinFormsWindowBackend=win,
                    LibreWinFormsRenderingBackend=ren,
                )
                self.assertEqual(rc, 0, diag)
                pkg_ids = {item["Identity"] for item in data["Items"]["PackageReference"]}
                self.assertIn("LibreWinForms.FerroUI", pkg_ids)
                self.assertNotIn("LibreWinForms.ProGPU", pkg_ids)
                self.assertIn("global::LibreWinForms.FerroUI.FerroPlatform.Register", code)
                self.assertIn(f"FerroHostWindowBackend.{exp_win}", code)
                self.assertIn(f"FerroHostRenderBackend.{exp_ren}", code)
                self.assertNotIn("ProGpuPlatform.Register", code)

    def test_ferroui_project_mode_and_standalone_drawing_identity(self):
        rc, diag, data, code = self.evaluate(
            LibreWinFormsReferenceMode="Project",
            LibreWinFormsPlatform="FerroUI",
            LibreWinFormsWindowBackend="Headless",
            LibreWinFormsRenderingBackend="SoftwareHeadless",
            LibreWinFormsUseProGpuSystemDrawing="false",
        )
        self.assertEqual(rc, 0, diag)
        proj_refs = [item["Identity"].replace("\\", "/") for item in data["Items"]["ProjectReference"]]
        self.assertTrue(any(p.endswith("src/LibreWinForms.FerroUI/LibreWinForms.FerroUI.csproj") for p in proj_refs), proj_refs)
        self.assertFalse(any("LibreWinForms.ProGPU" in p for p in proj_refs), proj_refs)
        self.assertEqual(data["Properties"]["_LibreWinFormsValidateProGpuDrawingIdentity"], "false")
        self.assertIn("FerroHostWindowBackend.Headless", code)
        self.assertIn("FerroHostRenderBackend.SoftwareHeadless", code)

    def test_ferroui_invalid_window_or_render_backend_fails_validation(self):
        rc1, diag1, _, _ = self.evaluate(
            LibreWinFormsPlatform="FerroUI",
            LibreWinFormsWindowBackend="BogusWindow",
            LibreWinFormsRenderingBackend="Auto",
        )
        self.assertNotEqual(rc1, 0, diag1)
        self.assertIn("Unsupported LibreWinFormsWindowBackend", diag1)

        rc2, diag2, _, _ = self.evaluate(
            LibreWinFormsPlatform="FerroUI",
            LibreWinFormsWindowBackend="Headless",
            LibreWinFormsRenderingBackend="BogusRender",
        )
        self.assertNotEqual(rc2, 0, diag2)
        self.assertIn("Unsupported LibreWinFormsRenderingBackend", diag2)

    def test_ferroui_admits_mobile_and_browser_target_frameworks(self):
        for tfm in ("net10.0-android", "net10.0-ios", "net10.0-maccatalyst", "net10.0-browser"):
            with self.subTest(tfm=tfm):
                rc, diag, data, code = self.evaluate(
                    TargetFramework=tfm,
                    LibreWinFormsPlatform="FerroUI",
                    LibreWinFormsWindowBackend="Auto",
                    LibreWinFormsRenderingBackend="SkiaGraphite",
                )
                self.assertEqual(rc, 0, diag)
                self.assertIn("FerroHostRenderBackend.SkiaGraphite", code)


if __name__ == "__main__":
    import sys

    if "--dotnet" in sys.argv:
        i = sys.argv.index("--dotnet")
        DOTNET = sys.argv[i + 1]
        del sys.argv[i : i + 2]
    unittest.main()
