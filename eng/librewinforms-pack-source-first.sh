#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet="${repo_root}/.dotnet/dotnet"
if [[ ! -x "${dotnet}" ]]; then
  dotnet="dotnet"
fi

export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-Major}"
export DOTNET_ROLL_FORWARD_TO_PRERELEASE="${DOTNET_ROLL_FORWARD_TO_PRERELEASE:-1}"

configuration="${LIBREWINFORMS_CONFIGURATION:-Release}"
export LibreWinFormsSourceRoot="${repo_root}/"
python3 "${repo_root}/external/ProGPU/eng/progpu-prepare-framework-sources.py"
package_target_framework="net10.0"
package_netcore_ref_version="10.0.5"
package_version="${LIBREWINFORMS_SOURCE_FIRST_PACKAGE_VERSION:-0.1.0-source-first}"
sdk_package_version="${LIBREWINFORMS_SOURCE_FIRST_SDK_PACKAGE_VERSION:-${package_version}}"
backend_package_version="${LIBREWINFORMS_SOURCE_FIRST_BACKEND_PACKAGE_VERSION:-${package_version}}"
progpu_package_version="${LIBREWINFORMS_SOURCE_FIRST_PROGPU_PACKAGE_VERSION:-${package_version}}"
package_output="${LIBREWINFORMS_SOURCE_FIRST_PACKAGE_OUTPUT:-${repo_root}/artifacts/packages/source-first}"
package_file="${package_output}/LibreWinForms.System.Windows.Forms.${package_version}.nupkg"
sdk_package_file="${package_output}/LibreWinForms.Sdk.${sdk_package_version}.nupkg"
backend_package_file="${package_output}/LibreWinForms.ProGPU.${backend_package_version}.nupkg"
progpu_drawing_package_file="${package_output}/ProGPU.System.Drawing.Common.${progpu_package_version}.nupkg"
smoke_root="$(mktemp -d -t librewinforms-source-package-smoke.XXXXXXXX)"
progpu_package_output="${smoke_root}/progpu-packages"
trap 'rm -rf "${smoke_root}"' EXIT

mkdir -p "${package_output}" "${progpu_package_output}"

PROGPU_CONFIGURATION="${configuration}" \
PROGPU_PACKAGE_VERSION="${progpu_package_version}" \
PROGPU_PACKAGE_OUTPUT="${progpu_package_output}" \
PROGPU_PACKAGE_GROUP=drawing-runtime \
  "${repo_root}/external/ProGPU/eng/progpu-pack.sh"
# Optional compiler payload is staged from the same complete qualified producer.
# Pack its real runtime/notices separately from the ordinary drawing closure.
"${dotnet}" pack "${repo_root}/external/ProGPU/src/ProGPU.Backend.Dx12/ProGPU.Backend.Dx12.csproj" \
  --configuration "${configuration}" --output "${progpu_package_output}" \
  -p:PackageVersion="${progpu_package_version}" -p:Version="${progpu_package_version}" \
  -p:ContinuousIntegrationBuild=true
"${repo_root}/external/ProGPU/eng/progpu-verify-dx12-package.sh" \
  "${progpu_package_output}/ProGPU.Backend.Dx12.${progpu_package_version}.nupkg"
if [[ "${ProGpuIncludeDawnSystemWarp:-false}" == "true" ]]; then
  python3 "${repo_root}/eng/librewinforms-verify-dawn-package.py" \
    --package "${progpu_package_output}/ProGPU.Backend.Dawn.${progpu_package_version}.nupkg" \
    --staged-root "${ProGpuDawnSystemWarpPayloadRoot:?Explicit Dawn publication requires its staged payload root}"
fi
cp "${progpu_package_output}"/*.nupkg "${progpu_package_output}"/*.snupkg "${package_output}/"
progpu_drawing_source_hash="$(sha256sum "${repo_root}/src/ProGPU.Drawing/System.Drawing.Common/bin/${configuration}/net10.0/System.Drawing.Common.dll" | cut -d' ' -f1)"

canonical_pack_config="${smoke_root}/canonical-NuGet.config"
cp "${repo_root}/NuGet.config" "${canonical_pack_config}"
"${dotnet}" nuget add source "${package_output}" \
  --name LibreWinFormsPinnedProGpu \
  --configfile "${canonical_pack_config}"
NUGET_PACKAGES="${smoke_root}/canonical-packages" "${dotnet}" restore \
  "${repo_root}/packaging/LibreWinForms.System.Windows.Forms/LibreWinForms.System.Windows.Forms.csproj" \
  --configfile "${canonical_pack_config}" \
  --force \
  --no-cache \
  -p:NetCurrent="${package_target_framework}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:MicrosoftNETCoreAppRefPackageVersion="${package_netcore_ref_version}" \
  -p:LibreWinFormsProGpuPackageVersion="${progpu_package_version}"
NUGET_PACKAGES="${smoke_root}/canonical-packages" "${dotnet}" pack \
  "${repo_root}/packaging/LibreWinForms.System.Windows.Forms/LibreWinForms.System.Windows.Forms.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  --no-restore \
  -p:PackageVersion="${package_version}" \
  -p:Version="${package_version}" \
  -p:NetCurrent="${package_target_framework}" \
  -p:MicrosoftNETCoreAppRefPackageVersion="${package_netcore_ref_version}" \
  -p:LibreWinFormsReferenceMode=Project \
  -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:LibreWinFormsProGpuPackageVersion="${progpu_package_version}" \
  -p:ContinuousIntegrationBuild=true

canonical_hash="$(sha256sum "${repo_root}/artifacts/bin/System.Windows.Forms/${configuration}/${package_target_framework}/System.Windows.Forms.dll" | cut -d' ' -f1)"
canonical_design_hash="$(sha256sum "${repo_root}/artifacts/bin/System.Windows.Forms.Design/${configuration}/${package_target_framework}/System.Windows.Forms.Design.dll" | cut -d' ' -f1)"
platform_canonical_hash="$(sha256sum "${repo_root}/artifacts/bin/LibreWinForms.Platform/${configuration}/${package_target_framework}/LibreWinForms.Platform.dll" | cut -d' ' -f1)"

backend_pack_config="${smoke_root}/backend-NuGet.config"
cp "${repo_root}/NuGet.config" "${backend_pack_config}"
"${dotnet}" nuget add source "${package_output}" \
  --name LibreWinFormsSourceFirstBackend \
  --configfile "${backend_pack_config}"
NUGET_PACKAGES="${smoke_root}/backend-packages" "${dotnet}" restore \
  "${repo_root}/packaging/LibreWinForms.ProGPU/LibreWinForms.ProGPU.Package.csproj" \
  --configfile "${backend_pack_config}" \
  --force \
  --no-cache \
  -p:NetCurrent="${package_target_framework}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:MicrosoftNETCoreAppRefPackageVersion="${package_netcore_ref_version}" \
  -p:LibreWinFormsCanonicalPackageVersion="${package_version}" \
  -p:LibreWinFormsProGpuPackageVersion="${progpu_package_version}"
NUGET_PACKAGES="${smoke_root}/backend-packages" "${dotnet}" pack \
  "${repo_root}/packaging/LibreWinForms.ProGPU/LibreWinForms.ProGPU.Package.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  --no-restore \
  -p:PackageVersion="${backend_package_version}" \
  -p:Version="${backend_package_version}" \
  -p:NetCurrent="${package_target_framework}" \
  -p:MicrosoftNETCoreAppRefPackageVersion="${package_netcore_ref_version}" \
  -p:LibreWinFormsCanonicalPackageVersion="${package_version}" \
  -p:LibreWinFormsProGpuPackageVersion="${progpu_package_version}" \
  -p:ContinuousIntegrationBuild=true

mkdir -p "${repo_root}/artifacts/log"
sdk_pack_contract_evidence="$(mktemp -d "${repo_root}/artifacts/log/analyzer-contract.ci-pack.XXXXXXXX")"
# The verifier requires ownership of a new directory; mktemp reserved its name.
rmdir "${sdk_pack_contract_evidence}"
python3 "${repo_root}/eng/librewinforms-sdk-analyzer-pack-contract.py" \
  --dotnet "${dotnet}" \
  --configuration "${configuration}" \
  --evidence-directory "${sdk_pack_contract_evidence}"

"${dotnet}" pack \
  "${repo_root}/src/LibreWinForms.Sdk/LibreWinForms.Sdk.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  -p:PackageVersion="${sdk_package_version}" \
  -p:Version="${sdk_package_version}" \
  -p:LibreWinFormsCanonicalPackageVersion="${package_version}" \
  -p:LibreWinFormsProGpuBackendPackageVersion="${backend_package_version}" \
  -p:LibreWinFormsProGpuPackageVersion="${progpu_package_version}" \
  -p:LibreWinFormsRuntimeTargetFramework="${package_target_framework}" \
  -p:ContinuousIntegrationBuild=true

"${dotnet}" pack \
  "${repo_root}/src/LibreWinForms.ApplicationIsolation/LibreWinForms.ApplicationIsolation.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  -p:PackageVersion="${package_version}" \
  -p:Version="${package_version}" \
  -p:ContinuousIntegrationBuild=true

if [[ ! -f "${package_file}" ]]; then
  echo "Canonical source-first package was not produced: ${package_file}" >&2
  exit 1
fi

if [[ ! -f "${sdk_package_file}" ]]; then
  echo "Source-first SDK package was not produced: ${sdk_package_file}" >&2
  exit 1
fi

if [[ ! -f "${backend_package_file}" ]]; then
  echo "Source-first ProGPU backend package was not produced: ${backend_package_file}" >&2
  exit 1
fi

if [[ ! -f "${progpu_drawing_package_file}" ]]; then
  echo "Pinned-source ProGPU drawing package was not produced: ${progpu_drawing_package_file}" >&2
  exit 1
fi

sdk_version_props="$(unzip -p "${sdk_package_file}" Sdk/LibreWinForms.Sdk.Versions.props)"
if ! grep -Fq "<LibreWinFormsPackagedRuntimeVersion>${package_version}</LibreWinFormsPackagedRuntimeVersion>" <<<"${sdk_version_props}" \
  || ! grep -Fq "<LibreWinFormsPackagedRuntimeTargetFramework>${package_target_framework}</LibreWinFormsPackagedRuntimeTargetFramework>" <<<"${sdk_version_props}" \
  || ! grep -Fq "<LibreWinFormsPackagedProGpuBackendVersion>${backend_package_version}</LibreWinFormsPackagedProGpuBackendVersion>" <<<"${sdk_version_props}" \
  || ! grep -Fq "<LibreWinFormsPackagedProGpuVersion>${progpu_package_version}</LibreWinFormsPackagedProGpuVersion>" <<<"${sdk_version_props}"; then
  echo "Source-first SDK package does not carry its exact runtime/backend/ProGPU version and target-framework closure." >&2
  exit 1
fi

required_entries=(
  "lib/${package_target_framework}/System.Windows.Forms.dll"
  "lib/${package_target_framework}/System.Windows.Forms.xml"
  "lib/${package_target_framework}/System.Windows.Forms.Design.dll"
  "lib/${package_target_framework}/System.Windows.Forms.Design.xml"
  "lib/${package_target_framework}/System.Windows.Forms.Primitives.dll"
  "lib/${package_target_framework}/System.Windows.Forms.Primitives.xml"
  "lib/${package_target_framework}/System.Private.Windows.Core.dll"
  "lib/${package_target_framework}/System.Private.Windows.Core.xml"
  "lib/${package_target_framework}/System.Private.Windows.GdiPlus.dll"
  "lib/${package_target_framework}/System.Private.Windows.GdiPlus.xml"
  "lib/${package_target_framework}/Accessibility.dll"
  "lib/${package_target_framework}/LibreWinForms.Platform.dll"
  "lib/${package_target_framework}/LibreWinForms.Platform.xml"
  "ref/${package_target_framework}/System.Windows.Forms.dll"
  "ref/${package_target_framework}/System.Windows.Forms.Design.dll"
  "ref/${package_target_framework}/System.Windows.Forms.Primitives.dll"
  "ref/${package_target_framework}/System.Private.Windows.Core.dll"
  "ref/${package_target_framework}/System.Private.Windows.GdiPlus.dll"
  "ref/${package_target_framework}/Accessibility.dll"
  "ref/${package_target_framework}/LibreWinForms.Platform.dll"
)

package_entries="$(unzip -Z1 "${package_file}")"
for required_entry in "${required_entries[@]}"; do
  if ! grep -Fxq "${required_entry}" <<<"${package_entries}"; then
    echo "Canonical source-first package is missing ${required_entry}." >&2
    exit 1
  fi
done

if grep -Eq "^lib/${package_target_framework}/(ProGPU\\.|System\\.Drawing\\.Common)" <<<"${package_entries}"; then
  echo "Canonical source-first package embeds ProGPU dependencies instead of declaring package dependencies." >&2
  exit 1
fi

implementation_hash="$(unzip -p "${package_file}" "lib/${package_target_framework}/System.Windows.Forms.dll" | sha256sum | cut -d' ' -f1)"
if [[ "${implementation_hash}" != "${canonical_hash}" ]]; then
  echo "Packed System.Windows.Forms.dll is not the current canonical build output." >&2
  exit 1
fi

design_implementation_hash="$(unzip -p "${package_file}" "lib/${package_target_framework}/System.Windows.Forms.Design.dll" | sha256sum | cut -d' ' -f1)"
if [[ "${design_implementation_hash}" != "${canonical_design_hash}" ]]; then
  echo "Packed System.Windows.Forms.Design.dll is not the current canonical build output." >&2
  exit 1
fi

platform_implementation_hash="$(unzip -p "${package_file}" "lib/${package_target_framework}/LibreWinForms.Platform.dll" | sha256sum | cut -d' ' -f1)"
if [[ "${platform_implementation_hash}" != "${platform_canonical_hash}" ]]; then
  echo "Packed LibreWinForms.Platform.dll is not the current source build output." >&2
  exit 1
fi

nuspec="$(unzip -p "${package_file}" LibreWinForms.System.Windows.Forms.nuspec)"
if ! grep -Fq "id=\"ProGPU.System.Drawing.Common\" version=\"${progpu_package_version}\"" <<<"${nuspec}"; then
  echo "Canonical source-first package does not declare the exact pinned-source ProGPU.System.Drawing.Common package." >&2
  exit 1
fi

progpu_drawing_package_hash="$(unzip -p "${progpu_drawing_package_file}" lib/net10.0/System.Drawing.Common.dll | sha256sum | cut -d' ' -f1)"
if [[ "${progpu_drawing_package_hash}" != "${progpu_drawing_source_hash}" ]]; then
  echo "Pinned-source ProGPU drawing package does not contain the exact submodule assembly." >&2
  exit 1
fi

backend_entries="$(unzip -Z1 "${backend_package_file}")"
for required_entry in \
  "lib/${package_target_framework}/LibreWinForms.ProGPU.dll" \
  "lib/${package_target_framework}/LibreWinForms.ProGPU.xml" \
  "ref/${package_target_framework}/LibreWinForms.ProGPU.dll"; do
  if ! grep -Fxq "${required_entry}" <<<"${backend_entries}"; then
    echo "Source-first ProGPU backend package is missing ${required_entry}." >&2
    exit 1
  fi
done

if grep -Eq "^lib/${package_target_framework}/(ProGPU\\.|System\\.Drawing\\.Common|LibreWinForms\\.Platform)" <<<"${backend_entries}"; then
  echo "Source-first ProGPU backend package embeds dependency assemblies." >&2
  exit 1
fi

backend_nuspec="$(unzip -p "${backend_package_file}" LibreWinForms.ProGPU.nuspec)"
if ! grep -Fq "id=\"LibreWinForms.System.Windows.Forms\" version=\"${package_version}\"" <<<"${backend_nuspec}" \
  || ! grep -Fq "id=\"ProGPU.System.Drawing.Common\" version=\"${progpu_package_version}\"" <<<"${backend_nuspec}"; then
  echo "Source-first ProGPU backend package does not declare the exact canonical runtime and pinned-source drawing dependencies." >&2
  exit 1
fi

backend_implementation_hash="$(unzip -p "${backend_package_file}" "lib/${package_target_framework}/LibreWinForms.ProGPU.dll" | sha256sum | cut -d' ' -f1)"
backend_source_hash="$(sha256sum "${repo_root}/artifacts/bin/LibreWinForms.ProGPU/${configuration}/${package_target_framework}/LibreWinForms.ProGPU.dll" | cut -d' ' -f1)"
if [[ "${backend_implementation_hash}" != "${backend_source_hash}" ]]; then
  echo "Packed LibreWinForms.ProGPU.dll is not the current source build output." >&2
  exit 1
fi

cp -R "${repo_root}/packaging/LibreWinForms.System.Windows.Forms.Smoke/." "${smoke_root}/"
cp "${repo_root}/NuGet.config" "${smoke_root}/NuGet.config"
"${dotnet}" nuget add source "${package_output}" \
  --name LibreWinFormsSourceFirst \
  --configfile "${smoke_root}/NuGet.config"

NUGET_PACKAGES="${smoke_root}/packages" "${dotnet}" restore \
  "${smoke_root}/LibreWinForms.System.Windows.Forms.Smoke.csproj" \
  --configfile "${smoke_root}/NuGet.config" \
  -p:SourceFirstPackageVersion="${package_version}"

NUGET_PACKAGES="${smoke_root}/packages" "${dotnet}" build \
  "${smoke_root}/LibreWinForms.System.Windows.Forms.Smoke.csproj" \
  --configuration "${configuration}" \
  --no-restore \
  -p:SourceFirstPackageVersion="${package_version}"

# Each consumer below intentionally restores into an isolated cache. Retire caches
# as soon as their phase is verified so the full packaging gate has bounded disk
# usage even when NuGet packages carry native assets for every supported RID.
rm -rf "${smoke_root}/canonical-packages" \
       "${smoke_root}/backend-packages" \
       "${smoke_root}/packages"

# Capture the packed analyzers against their original source producer outputs
# before Project consumers rebuild those paths with different build properties.
# Retain this digest outside the snapshot; later verification cannot self-trust a
# rewritten manifest. The existing SDK Project smoke still owns the cold build.
python3 "${repo_root}/eng/test-librewinforms-analyzer-snapshot.py"
python3 "${repo_root}/eng/test-librewinforms-analyzer-cache.py"
python3 "${repo_root}/eng/test-librewinforms-analyzer-scheduling.py"
echo "Capturing original SDK analyzer producer generation."
mkdir -p "${repo_root}/artifacts/log"
analyzer_evidence_root="$(mktemp -d "${repo_root}/artifacts/log/analyzer-contract.XXXXXXXX")"
analyzer_manifest_sha256="$(python3 "${repo_root}/eng/librewinforms-analyzer-contract.py" \
  --package-source "${package_output}" \
  --sdk-version "${sdk_package_version}" \
  --configuration "${configuration}" \
  --capture-producer \
  --evidence-directory "${analyzer_evidence_root}/producer")"
printf '%s\n' "${analyzer_manifest_sha256}" >"${analyzer_evidence_root}/capture-manifest.sha256"

sdk_smoke_source="${repo_root}/packaging/LibreWinForms.Sdk.SourceFirstSmoke"
sdk_smoke_root="${smoke_root}/sdk-project"
sdk_smoke_project="${sdk_smoke_root}/LibreWinForms.Sdk.SourceFirstSmoke.csproj"
sdk_smoke_config="${sdk_smoke_root}/NuGet.config"
sdk_smoke_properties=(
  -p:LibreWinFormsSourceRoot="${repo_root}/"
  -p:LibreWinFormsUseCanonicalRuntime=true
  -p:LibreWinFormsUseProGpuSystemDrawing=true
  -p:LibreWinFormsReferenceMode=Project
  -p:MicrosoftNETCoreAppRefPackageVersion=
)

mkdir -p "${sdk_smoke_root}"
sed "s#LibreWinForms.Sdk/0.1.0-source-first-sdk#LibreWinForms.Sdk/${sdk_package_version}#" \
  "${sdk_smoke_source}/LibreWinForms.Sdk.SourceFirstSmoke.csproj" \
  >"${sdk_smoke_project}"
cp "${sdk_smoke_source}/Program.cs" "${sdk_smoke_root}/"
cp "${sdk_smoke_source}/CanonicalApiContracts.cs" "${sdk_smoke_root}/"
cp "${repo_root}/NuGet.config" "${sdk_smoke_config}"
"${dotnet}" nuget add source "${package_output}" \
  --name LibreWinFormsSourceFirstSdk \
  --configfile "${sdk_smoke_config}"

NUGET_PACKAGES="${smoke_root}/sdk-packages" "${dotnet}" restore \
  "${sdk_smoke_project}" \
  --configfile "${sdk_smoke_config}" \
  --force \
  --no-cache \
  "${sdk_smoke_properties[@]}"

NUGET_PACKAGES="${smoke_root}/sdk-packages" "${dotnet}" build \
  "${sdk_smoke_project}" \
  --configuration "${configuration}" \
  --no-restore \
  "${sdk_smoke_properties[@]}"

sdk_smoke_output="${sdk_smoke_root}/bin/${configuration}/net11.0"
sdk_smoke_deps="${sdk_smoke_output}/LibreWinForms.Sdk.SourceFirstSmoke.deps.json"
sdk_smoke_drawing="${sdk_smoke_output}/System.Drawing.Common.dll"
sdk_smoke_bootstrap="${sdk_smoke_root}/obj/${configuration}/net11.0/LibreWinForms.ApplicationBootstrap.g.cs"
source_drawing="${repo_root}/src/ProGPU.Drawing/System.Drawing.Common/bin/${configuration}/net10.0/System.Drawing.Common.dll"

if [[ ! -f "${sdk_smoke_bootstrap}" ]] || ! grep -Fq 'LibreWinForms.ProGPU.ProGpuPlatform.Register()' "${sdk_smoke_bootstrap}"; then
  echo "Source-first SDK smoke did not generate the canonical ProGPU bootstrap." >&2
  exit 1
fi

if grep -Fq 'WindowsFormsHost.EnableWindowsFormsInterop()' "${sdk_smoke_bootstrap}"; then
  echo "Source-first SDK smoke generated the compatibility WindowsFormsIntegration bootstrap." >&2
  exit 1
fi

if [[ ! -f "${sdk_smoke_deps}" ]] || ! grep -Fq '"System.Drawing.Common": "10.0.0.0"' "${sdk_smoke_deps}"; then
  echo "Source-first SDK smoke dependency manifest does not select ProGPU System.Drawing.Common." >&2
  exit 1
fi

if grep -Fq '"System.Drawing.Common/11.0.0-dev"' "${sdk_smoke_deps}"; then
  echo "Source-first SDK smoke dependency manifest retains the official Windows drawing project." >&2
  exit 1
fi

sdk_smoke_drawing_hash="$(sha256sum "${sdk_smoke_drawing}" | cut -d' ' -f1)"
source_drawing_hash="$(sha256sum "${source_drawing}" | cut -d' ' -f1)"
if [[ "${sdk_smoke_drawing_hash}" != "${source_drawing_hash}" ]]; then
  echo "Source-first SDK smoke output does not contain the exact ProGPU submodule drawing assembly." >&2
  exit 1
fi

NUGET_PACKAGES="${smoke_root}/sdk-packages" "${dotnet}" run \
  --project "${sdk_smoke_project}" \
  --configuration "${configuration}" \
  --no-build \
  --no-restore \
  "${sdk_smoke_properties[@]}"

sdk_compatibility_rejection_log="${smoke_root}/sdk-compatibility-rejection.log"
if NUGET_PACKAGES="${smoke_root}/sdk-packages" "${dotnet}" build \
  "${sdk_smoke_project}" \
  --configuration "${configuration}" \
  --no-restore \
  "${sdk_smoke_properties[@]}" \
  -p:LibreWinFormsUseCanonicalRuntime=false \
  >"${sdk_compatibility_rejection_log}" 2>&1; then
  echo "LibreWinForms.Sdk unexpectedly accepted LibreWinFormsUseCanonicalRuntime=false." >&2
  exit 1
fi
if ! grep -Fq 'LibreWinForms.Sdk is canonical-only' "${sdk_compatibility_rejection_log}"; then
  cat "${sdk_compatibility_rejection_log}" >&2
  echo "LibreWinForms.Sdk compatibility rejection did not report the canonical-only contract." >&2
  exit 1
fi

sdk_local_artifacts_rejection_log="${smoke_root}/sdk-local-artifacts-rejection.log"
if NUGET_PACKAGES="${smoke_root}/sdk-packages" "${dotnet}" build \
  "${sdk_smoke_project}" \
  --configuration "${configuration}" \
  --no-restore \
  "${sdk_smoke_properties[@]}" \
  -p:LibreWinFormsReferenceMode=LocalArtifacts \
  >"${sdk_local_artifacts_rejection_log}" 2>&1; then
  echo "LibreWinForms.Sdk unexpectedly accepted LibreWinFormsReferenceMode=LocalArtifacts." >&2
  exit 1
fi
if ! grep -Fq 'supports only canonical Project or Package reference modes' "${sdk_local_artifacts_rejection_log}"; then
  cat "${sdk_local_artifacts_rejection_log}" >&2
  echo "LibreWinForms.Sdk LocalArtifacts rejection did not report the canonical reference-mode contract." >&2
  exit 1
fi

# The later Project diagnostic consumers reference these same source projects.
# Keep their already-owned package paths stable: deleting this cache and restoring
# identical DLLs elsewhere changes CoreCompileInputs and recompiles the runtime.
# Package-mode consumers below still restore into their own independent cache.
rm -rf "${sdk_smoke_root}"

sdk_package_smoke_root="${smoke_root}/sdk-package-project"
sdk_package_smoke_project="${sdk_package_smoke_root}/LibreWinForms.Sdk.SourceFirstSmoke.csproj"
sdk_package_smoke_config="${sdk_package_smoke_root}/NuGet.config"
sdk_package_smoke_properties=(
  -p:LibreWinFormsUseCanonicalRuntime=true
  -p:LibreWinFormsUseProGpuSystemDrawing=true
  -p:LibreWinFormsReferenceMode=Package
  -p:LibreWinFormsCanonicalPackageVersion="${package_version}"
  -p:LibreWinFormsProGpuBackendPackageVersion="${backend_package_version}"
  -p:MicrosoftNETCoreAppRefPackageVersion=
)

mkdir -p "${sdk_package_smoke_root}"
sed "s#LibreWinForms.Sdk/0.1.0-source-first-sdk#LibreWinForms.Sdk/${sdk_package_version}#" \
  "${sdk_smoke_source}/LibreWinForms.Sdk.SourceFirstSmoke.csproj" \
  >"${sdk_package_smoke_project}"
cp "${sdk_smoke_source}/Program.cs" "${sdk_package_smoke_root}/"
cp "${sdk_smoke_source}/CanonicalApiContracts.cs" "${sdk_package_smoke_root}/"
cp "${repo_root}/NuGet.config" "${sdk_package_smoke_config}"
"${dotnet}" nuget add source "${package_output}" \
  --name LibreWinFormsSourceFirstSdkPackages \
  --configfile "${sdk_package_smoke_config}"

NUGET_PACKAGES="${smoke_root}/sdk-package-packages" "${dotnet}" restore \
  "${sdk_package_smoke_project}" \
  --configfile "${sdk_package_smoke_config}" \
  --force \
  --no-cache \
  "${sdk_package_smoke_properties[@]}"
NUGET_PACKAGES="${smoke_root}/sdk-package-packages" "${dotnet}" build \
  "${sdk_package_smoke_project}" \
  --configuration "${configuration}" \
  --no-restore \
  "${sdk_package_smoke_properties[@]}"

sdk_package_smoke_output="${sdk_package_smoke_root}/bin/${configuration}/net11.0"
sdk_package_smoke_deps="${sdk_package_smoke_output}/LibreWinForms.Sdk.SourceFirstSmoke.deps.json"
sdk_package_smoke_bootstrap="${sdk_package_smoke_root}/obj/${configuration}/net11.0/LibreWinForms.ApplicationBootstrap.g.cs"
sdk_package_smoke_drawing="${sdk_package_smoke_output}/System.Drawing.Common.dll"
sdk_package_smoke_backend="${sdk_package_smoke_output}/LibreWinForms.ProGPU.dll"
sdk_package_drawing_source="${smoke_root}/sdk-package-packages/progpu.system.drawing.common/${progpu_package_version}/lib/net10.0/System.Drawing.Common.dll"

if [[ ! -f "${sdk_package_smoke_bootstrap}" ]] || ! grep -Fq 'LibreWinForms.ProGPU.ProGpuPlatform.Register()' "${sdk_package_smoke_bootstrap}"; then
  echo "Source-first SDK package-mode smoke did not generate the canonical ProGPU bootstrap." >&2
  exit 1
fi
if grep -Fq 'WindowsFormsHost.EnableWindowsFormsInterop()' "${sdk_package_smoke_bootstrap}"; then
  echo "Source-first SDK package-mode smoke generated the compatibility WindowsFormsIntegration bootstrap." >&2
  exit 1
fi
if [[ ! -f "${sdk_package_smoke_deps}" ]] \
  || ! grep -Fq "\"LibreWinForms.ProGPU/${backend_package_version}\"" "${sdk_package_smoke_deps}" \
  || ! grep -Fq "\"LibreWinForms.System.Windows.Forms/${package_version}\"" "${sdk_package_smoke_deps}" \
  || ! grep -Fq "\"ProGPU.System.Drawing.Common/${progpu_package_version}\"" "${sdk_package_smoke_deps}" \
  || ! grep -Fq '"assemblyVersion": "10.0.0.0"' "${sdk_package_smoke_deps}"; then
  echo "Source-first SDK package-mode dependency manifest does not select the canonical runtime, backend, and pinned-source ProGPU drawing closure." >&2
  exit 1
fi
if grep -Fq '"System.Drawing.Common/11.0.0-dev"' "${sdk_package_smoke_deps}"; then
  echo "Source-first SDK package-mode dependency manifest retains the official Windows drawing project." >&2
  exit 1
fi

sdk_package_smoke_backend_hash="$(sha256sum "${sdk_package_smoke_backend}" | cut -d' ' -f1)"
if [[ "${sdk_package_smoke_backend_hash}" != "${backend_implementation_hash}" ]]; then
  echo "Source-first SDK package-mode output does not contain the packed LibreWinForms.ProGPU backend." >&2
  exit 1
fi
sdk_package_smoke_drawing_hash="$(sha256sum "${sdk_package_smoke_drawing}" | cut -d' ' -f1)"
sdk_package_drawing_source_hash="$(sha256sum "${sdk_package_drawing_source}" | cut -d' ' -f1)"
if [[ "${sdk_package_smoke_drawing_hash}" != "${sdk_package_drawing_source_hash}" ]] \
  || [[ "${sdk_package_smoke_drawing_hash}" != "${progpu_drawing_source_hash}" ]]; then
  echo "Source-first SDK package-mode output does not contain the exact pinned-source ProGPU drawing payload." >&2
  exit 1
fi

NUGET_PACKAGES="${smoke_root}/sdk-package-packages" "${dotnet}" run \
  --project "${sdk_package_smoke_project}" \
  --configuration "${configuration}" \
  --no-build \
  --no-restore \
  "${sdk_package_smoke_properties[@]}"

# Compile the optional typed observer against these same fresh Package products.
# This never launches either desktop consumer and cannot skip the observer.
python3 "${repo_root}/eng/librewinforms-popup-observer-package.py" \
  --dotnet "${dotnet}" \
  --feed "${package_output}" \
  --configuration "${configuration}" \
  --sdk-version "${sdk_package_version}" \
  --canonical-version "${package_version}" \
  --backend-version "${backend_package_version}" \
  --drawing-version "${progpu_package_version}" \
  --forms-sha256 "${implementation_hash}" \
  --backend-sha256 "${backend_implementation_hash}" \
  --drawing-sha256 "${progpu_drawing_source_hash}"

# Use the exact just-produced package closure and consumer output. The Microsoft
# negative control is restored only into the test's isolated temporary cache.
python3 "${repo_root}/eng/test-drawing-runtime-identity.py" \
  --dotnet "${dotnet}" \
  --framework net11.0 \
  --progpu-drawing "${sdk_package_smoke_drawing}" \
  --canonical-directory "${sdk_package_smoke_output}" \
  --package-feed "${package_output}" \
  --canonical-version "${package_version}" \
  --backend-version "${backend_package_version}" \
  --sdk-version "${sdk_package_version}"

python3 "${repo_root}/eng/test-application-isolation.py" \
  --dotnet "${dotnet}" \
  --package-feed "${package_output}" \
  --package-version "${package_version}" \
  --sdk-version "${sdk_package_version}" \
  --progpu-version "${progpu_package_version}"

# Original mandatory Project/Package smokes run first, with their original cold
# build ownership. The unchanged per-case 300-second diagnostic gate compares
# the archive with the captured producer bytes both before and after consumers.
echo "Verifying original SDK analyzer payload and CSharp/VisualBasic source/package diagnostics."
python3 "${repo_root}/eng/librewinforms-analyzer-contract.py" \
  --package-source "${package_output}" \
  --sdk-version "${sdk_package_version}" \
  --runtime-version "${package_version}" \
  --parallel-modes \
  --configuration "${configuration}" \
  --dotnet "${dotnet}" \
  --scratch-parent "${smoke_root}" \
  --project-packages "${smoke_root}/sdk-packages" \
  --producer-snapshot "${analyzer_evidence_root}/producer" \
  --producer-manifest-sha256 "${analyzer_manifest_sha256}" \
  --evidence-directory "${analyzer_evidence_root}/results"

# Keep all original source/package/analyzer controls above. This separate
# contract compares actual payload TFMs and compiles the minimal portable SDK
# application without launching it or replacing any original smoke consumer.
python3 "${repo_root}/eng/librewinforms-sdk-framework-contract.py" \
  --package-source "${package_output}" \
  --dependency-source https://api.nuget.org/v3/index.json \
  --sdk-version "${sdk_package_version}" \
  --configuration "${configuration}" \
  --dotnet "${dotnet}" \
  --evidence-directory "${analyzer_evidence_root}/sdk-framework"

echo "Canonical source-first package validated: ${package_file}"
echo "Source-first ProGPU backend package validated: ${backend_package_file}"
echo "Source-first SDK package validated: ${sdk_package_file}"
echo "System.Windows.Forms SHA-256: ${implementation_hash}"
echo "System.Windows.Forms.Design SHA-256: ${design_implementation_hash}"
echo "LibreWinForms.Platform SHA-256: ${platform_implementation_hash}"
echo "LibreWinForms.ProGPU SHA-256: ${backend_implementation_hash}"
echo "SDK smoke System.Drawing.Common SHA-256: ${sdk_smoke_drawing_hash}"
echo "SDK package-mode System.Drawing.Common SHA-256: ${sdk_package_smoke_drawing_hash}"
echo "Fresh-cache canonical package consumer validated with warnings treated as errors."
echo "Fresh-cache source-first SDK project-mode consumer built and ran with the ProGPU bootstrap."
echo "Fresh-cache source-first SDK package-mode consumer built and ran with canonical packages and the pinned-source ProGPU bootstrap."
echo "LibreWinForms.Sdk rejected compatibility-runtime and LocalArtifacts fallback selection."
