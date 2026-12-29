"""Evaluate LibreWinForms.Sdk language support for C#, Visual Basic, and F# (SilkNet/ProGPU and FerroUI)."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
DOTNET = shutil.which("dotnet") or "dotnet"


class SdkLanguagesTests(unittest.TestCase):
    def evaluate(self, language: str, ext: str, targets: tuple[str, ...], **changes):
        settings = dict(
            TargetFramework="net11.0",
            OutputType="WinExe",
            Language=language,
            LibreWinFormsUseCanonicalRuntime="true",
            LibreWinFormsUsePortableFrameworkReferences="true",
            LibreWinFormsUseSystemWindowsForms="true",
            LibreWinFormsGenerateApplicationBootstrap="true",
            LibreWinFormsReferenceMode="Package",
            LibreWinFormsPackagedRuntimeTargetFramework="net11.0",
            LibreWinFormsVersion="1.2.3",
            LibreWinFormsCanonicalPackageVersion="1.2.3",
            LibreWinFormsProGpuBackendPackageVersion="1.2.3",
            LibreWinFormsFerroUiBackendPackageVersion="1.2.3",
            LibreWinFormsSourceRoot=str(ROOT) + "/",
        )
        settings.update(changes)
        with tempfile.TemporaryDirectory(prefix=f"forms-lang-{ext}-") as directory:
            root = Path(directory)
            project = ET.Element("Project")
            properties = ET.SubElement(project, "PropertyGroup")
            settings["IntermediateOutputPath"] = str(root / "obj") + "/"
            for key, value in settings.items():
                if value is not None:
                    ET.SubElement(properties, key).text = value
            item_group = ET.SubElement(project, "ItemGroup")
            ET.SubElement(item_group, "Compile", Include=f"Program.{ext}")
            ET.SubElement(project, "Import", Project=str(ROOT / "src/LibreWinForms.Sdk/targets/LibreWinForms.Sdk.props"))
            ET.SubElement(project, "Import", Project=str(ROOT / "src/LibreWinForms.Sdk/targets/LibreWinForms.Sdk.targets"))
            path = root / f"App.{ext}proj"
            ET.ElementTree(project).write(path)
            result_file = root / "evaluation.json"
            cmd = [
                DOTNET,
                "msbuild",
                str(path),
                "-nologo",
                "-t:" + ";".join(targets),
                "-getItem:Compile,Using,Import",
                "-getResultOutputFile:" + str(result_file),
            ]
            result = subprocess.run(cmd, capture_output=True, text=True)
            diagnostics = result.stdout + result.stderr
            data = json.loads(result_file.read_text(encoding="utf-8-sig")) if result.returncode == 0 and result_file.is_file() else None
            generated = {
                p.name: p.read_text(encoding="utf-8")
                for p in (root / "obj").glob("LibreWinForms.*.g.*")
            } if (root / "obj").is_dir() else {}
            return result.returncode, diagnostics, data, generated

    def test_vb_generates_vb_bootstrap_and_configuration_never_cs(self):
        rc, diag, data, generated = self.evaluate(
            "VB",
            "vb",
            ("_LibreWinFormsGenerateApplicationBootstrap", "_LibreWinFormsGenerateApplicationConfiguration",
             "_LibreWinFormsGenerateApplicationBootstrapVb", "_LibreWinFormsGenerateApplicationConfigurationVb"),
        )
        self.assertEqual(rc, 0, diag)
        self.assertIn("LibreWinForms.ApplicationBootstrap.g.vb", generated)
        self.assertIn("LibreWinForms.ApplicationConfiguration.g.vb", generated)
        self.assertNotIn("LibreWinForms.ApplicationBootstrap.g.cs", generated)
        self.assertNotIn("LibreWinForms.ApplicationConfiguration.g.cs", generated)
        bootstrap = generated["LibreWinForms.ApplicationBootstrap.g.vb"]
        self.assertIn("<Assembly: Global.LibreWinForms.Platform.LibrePlatformBootstrap(", bootstrap)
        self.assertIn("Global.LibreWinForms.ProGPU.ProGpuPlatform.Register()", bootstrap)
        imports = {item["Identity"] for item in data["Items"]["Import"]}
        self.assertIn("System.Drawing", imports)
        self.assertIn("System.Windows.Forms", imports)
        compiles = [item["Identity"] for item in data["Items"]["Compile"]]
        self.assertFalse(any(c.endswith(".cs") for c in compiles), compiles)

    def test_vb_ferroui_generates_vb_ferroui_bootstrap(self):
        rc, diag, _, generated = self.evaluate(
            "VB",
            "vb",
            ("_LibreWinFormsGenerateApplicationBootstrapVb",),
            LibreWinFormsPlatform="FerroUI",
            LibreWinFormsWindowBackend="Headless",
            LibreWinFormsRenderingBackend="Skia",
        )
        self.assertEqual(rc, 0, diag)
        bootstrap = generated["LibreWinForms.ApplicationBootstrap.g.vb"]
        self.assertIn("Global.LibreWinForms.FerroUI.FerroPlatform.Register(", bootstrap)
        self.assertIn("FerroHostWindowBackend.Headless", bootstrap)
        self.assertIn("FerroHostRenderBackend.Skia", bootstrap)

    def test_fsharp_generates_fs_bootstrap_prepended_before_user_program(self):
        rc, diag, data, generated = self.evaluate(
            "F#",
            "fs",
            ("_LibreWinFormsGenerateApplicationBootstrap", "_LibreWinFormsGenerateApplicationConfiguration",
             "_LibreWinFormsGenerateApplicationBootstrapFs", "_LibreWinFormsGenerateApplicationConfigurationFs"),
        )
        self.assertEqual(rc, 0, diag)
        self.assertIn("LibreWinForms.ApplicationBootstrap.g.fs", generated)
        self.assertIn("LibreWinForms.ApplicationConfiguration.g.fs", generated)
        self.assertNotIn("LibreWinForms.ApplicationBootstrap.g.cs", generated)
        self.assertNotIn("LibreWinForms.ApplicationConfiguration.g.cs", generated)
        bootstrap = generated["LibreWinForms.ApplicationBootstrap.g.fs"]
        self.assertIn("[<assembly: LibreWinForms.Platform.LibrePlatformBootstrap(", bootstrap)
        self.assertIn("LibreWinForms.ProGPU.ProGpuPlatform.Register()", bootstrap)
        compiles = [Path(item["Identity"]).name for item in data["Items"]["Compile"]]
        self.assertFalse(any(c.endswith(".cs") for c in compiles), compiles)
        # Program.fs MUST remain last so F# EntryPoint / implicit top-level main works.
        self.assertEqual(compiles[-1], "Program.fs", compiles)

    def test_fsharp_ferroui_generates_fs_ferroui_bootstrap(self):
        rc, diag, _, generated = self.evaluate(
            "F#",
            "fs",
            ("_LibreWinFormsGenerateApplicationBootstrapFs",),
            LibreWinFormsPlatform="FerroUI",
            LibreWinFormsWindowBackend="Headless",
            LibreWinFormsRenderingBackend="SoftwareHeadless",
        )
        self.assertEqual(rc, 0, diag)
        bootstrap = generated["LibreWinForms.ApplicationBootstrap.g.fs"]
        self.assertIn("LibreWinForms.FerroUI.FerroPlatform.Register(", bootstrap)
        self.assertIn("FerroHostWindowBackend.Headless", bootstrap)
        self.assertIn("FerroHostRenderBackend.SoftwareHeadless", bootstrap)

    def test_real_vb_and_fsharp_projects_compile_and_bootstrap_at_startup(self):
        with tempfile.TemporaryDirectory(prefix="forms-lang-e2e-") as directory:
            root = Path(directory)
            # Isolate from repo Directory.Build.* while resolving LibreWinForms.Sdk from source.
            (root / "Directory.Build.props").write_text("<Project />\n", encoding="utf-8")
            (root / "Directory.Build.targets").write_text("<Project />\n", encoding="utf-8")
            nuget_cfg = ROOT / "NuGet.config"
            if nuget_cfg.is_file():
                shutil.copy2(nuget_cfg, root / "NuGet.config")

            sdk_props = str(ROOT / "src/LibreWinForms.Sdk/Sdk/Sdk.props")
            sdk_targets = str(ROOT / "src/LibreWinForms.Sdk/Sdk/Sdk.targets")
            source_root = str(ROOT) + "/"

            # 1) Visual Basic application (FerroUI Headless so it builds AND runs completely headlessly!)
            vb_dir = root / "VbApp"
            vb_dir.mkdir()
            (vb_dir / "VbApp.vbproj").write_text(f"""<Project>
  <Import Project="{sdk_props}" />
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <LibreWinFormsReferenceMode>Project</LibreWinFormsReferenceMode>
    <LibreWinFormsSourceRoot>{source_root}</LibreWinFormsSourceRoot>
    <LibreWinFormsPlatform>FerroUI</LibreWinFormsPlatform>
    <LibreWinFormsWindowBackend>Headless</LibreWinFormsWindowBackend>
    <LibreWinFormsRenderingBackend>SoftwareHeadless</LibreWinFormsRenderingBackend>
    <OptionStrict>On</OptionStrict>
    <OptionExplicit>On</OptionExplicit>
  </PropertyGroup>
  <Import Project="{sdk_targets}" />
</Project>
""", encoding="utf-8")
            (vb_dir / "Program.vb").write_text("""Module Program
    Sub Main()
        ApplicationConfiguration.Initialize()
        If Not LibreWinForms.Platform.LibrePlatform.IsRegistered Then
            Throw New System.InvalidOperationException("VB platform bootstrap did not register.")
        End If
        Dim form As New Form() With {.Text = "VB OK"}
        System.Console.WriteLine("VB_BOOTSTRAPPED:" & form.Text)
        form.Dispose()
    End Sub
End Module
""", encoding="utf-8")

            # 2) F# application with [<EntryPoint>] (FerroUI Headless so it builds AND runs headlessly!)
            fs_dir = root / "FsApp"
            fs_dir.mkdir()
            (fs_dir / "FsApp.fsproj").write_text(f"""<Project>
  <Import Project="{sdk_props}" />
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <LibreWinFormsReferenceMode>Project</LibreWinFormsReferenceMode>
    <LibreWinFormsSourceRoot>{source_root}</LibreWinFormsSourceRoot>
    <LibreWinFormsPlatform>FerroUI</LibreWinFormsPlatform>
    <LibreWinFormsWindowBackend>Headless</LibreWinFormsWindowBackend>
    <LibreWinFormsRenderingBackend>SoftwareHeadless</LibreWinFormsRenderingBackend>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
  </ItemGroup>
  <Import Project="{sdk_targets}" />
</Project>
""", encoding="utf-8")
            (fs_dir / "Program.fs").write_text("""open System
open System.Windows.Forms

[<EntryPoint>]
let main _ =
    ApplicationConfiguration.Initialize()
    if not LibreWinForms.Platform.LibrePlatform.IsRegistered then
        failwith "F# platform bootstrap did not register."
    use form = new Form(Text = "FS OK")
    printfn "FS_BOOTSTRAPPED:%s" form.Text
    0
""", encoding="utf-8")

            # 3) Visual Basic & F# compile-only check with default SilkNet/ProGPU platform too
            vb_progpu_dir = root / "VbProGpuApp"
            vb_progpu_dir.mkdir()
            (vb_progpu_dir / "VbProGpuApp.vbproj").write_text(f"""<Project>
  <Import Project="{sdk_props}" />
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>WinExe</OutputType>
    <LibreWinFormsReferenceMode>Project</LibreWinFormsReferenceMode>
    <LibreWinFormsSourceRoot>{source_root}</LibreWinFormsSourceRoot>
    <OptionStrict>On</OptionStrict>
  </PropertyGroup>
  <Import Project="{sdk_targets}" />
</Project>
""", encoding="utf-8")
            (vb_progpu_dir / "Program.vb").write_text("""Module Program
    Sub Main()
        ApplicationConfiguration.Initialize()
        Dim form As New Form() With {.Text = "VB ProGPU"}
        form.Dispose()
    End Sub
End Module
""", encoding="utf-8")

            fs_progpu_dir = root / "FsProGpuApp"
            fs_progpu_dir.mkdir()
            (fs_progpu_dir / "FsProGpuApp.fsproj").write_text(f"""<Project>
  <Import Project="{sdk_props}" />
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>WinExe</OutputType>
    <LibreWinFormsReferenceMode>Project</LibreWinFormsReferenceMode>
    <LibreWinFormsSourceRoot>{source_root}</LibreWinFormsSourceRoot>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
  </ItemGroup>
  <Import Project="{sdk_targets}" />
</Project>
""", encoding="utf-8")
            (fs_progpu_dir / "Program.fs").write_text("""open System.Windows.Forms
ApplicationConfiguration.Initialize()
use form = new Form(Text = "FS ProGPU")
ignore form
""", encoding="utf-8")

            for proj, expected_out in [
                (vb_dir / "VbApp.vbproj", "VB_BOOTSTRAPPED:VB OK"),
                (fs_dir / "FsApp.fsproj", "FS_BOOTSTRAPPED:FS OK"),
            ]:
                run = subprocess.run([DOTNET, "run", "--project", str(proj), "-c", "Release"], capture_output=True, text=True)
                self.assertEqual(run.returncode, 0, f"{proj} run failed:\nSTDOUT:\n{run.stdout}\nSTDERR:\n{run.stderr}")
                self.assertIn(expected_out, run.stdout, run.stdout)

            for proj in [vb_progpu_dir / "VbProGpuApp.vbproj", fs_progpu_dir / "FsProGpuApp.fsproj"]:
                bld = subprocess.run([DOTNET, "build", str(proj), "-c", "Release", "--nologo"], capture_output=True, text=True)
                self.assertEqual(bld.returncode, 0, f"{proj} build failed:\nSTDOUT:\n{bld.stdout}\nSTDERR:\n{bld.stderr}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--dotnet", default=DOTNET)
    args, remaining = parser.parse_known_args()
    DOTNET = args.dotnet
    unittest.main(argv=[sys.argv[0]] + remaining)
