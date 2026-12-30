#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet="${DOTNET_CMD:-${repo_root}/eng/common/dotnet.sh}"
if [[ ! -x "${dotnet}" ]]; then
  dotnet="dotnet"
fi

configuration="${LIBREWINFORMS_CONFIGURATION:-Release}"
package_version="${LIBREWINFORMS_PACKAGE_VERSION:-0.1.0-preview.74}"
target_framework="${LIBREWINFORMS_TFM:-net10.0}"
package_output="${LIBREWINFORMS_PACKAGE_OUTPUT:-${repo_root}/artifacts/packages/${configuration}}"

mkdir -p "${package_output}"

echo "Packing LibreWinForms.FerroUI ${package_version} (${target_framework})..."
"${dotnet}" pack "${repo_root}/packaging/LibreWinForms.FerroUI/LibreWinForms.FerroUI.Package.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  --verbosity minimal \
  -p:NetCurrent="${target_framework}" \
  -p:Version="${package_version}" \
  -p:PackageVersion="${package_version}" \
  -p:LibreWinFormsCanonicalPackageVersion="${package_version}" \
  "$@"

echo "Packing LibreWinForms.Sdk.WebAssembly ${package_version}..."
"${dotnet}" pack "${repo_root}/src/LibreWinForms.Sdk.WebAssembly/LibreWinForms.Sdk.WebAssembly.csproj" \
  --configuration "${configuration}" \
  --output "${package_output}" \
  --verbosity minimal \
  -p:Version="${package_version}" \
  -p:PackageVersion="${package_version}" \
  "$@"

echo "Packed LibreWinForms FerroUI & WebAssembly SDK packages into ${package_output}."
