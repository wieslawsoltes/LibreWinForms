#!/usr/bin/env bash
set -euo pipefail

# The repository SDK can be newer than the portable net10 target. Keep every
# test host launched by this gate on the same explicit runtime roll-forward
# policy instead of relying on caller-specific environment setup.
export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-Major}"
export DOTNET_ROLL_FORWARD_TO_PRERELEASE="${DOTNET_ROLL_FORWARD_TO_PRERELEASE:-1}"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
configuration="${CONFIGURATION:-Release}"
progpu_root="${repo_root}/external/ProGPU"
export LibreWinFormsSourceRoot="${repo_root}/"
drawing_tests="${repo_root}/src/ProGPU.Drawing/System.Drawing.Common.Tests/System.Drawing.Common.Tests.csproj"
portable_net_current="net10.0"

run_test_project() {
  local project="$1"
  local minimum_tests="$2"
  shift 2

  "${repo_root}/eng/common/dotnet.sh" build \
    "${project}" \
    --configuration "${configuration}" \
    --nologo \
    -t:Rebuild \
    -p:NetCurrent="${portable_net_current}" \
    -p:MicrosoftNETCoreAppRefPackageVersion= \
    "$@"
  "${repo_root}/eng/common/dotnet.sh" run \
    --project "${project}" \
    --configuration "${configuration}" \
    --no-build \
    -p:NetCurrent="${portable_net_current}" \
    -- \
    --minimum-expected-tests "${minimum_tests}"
}

if [[ ! -f "${progpu_root}/src/ProGPU.Backend/ProGPU.Backend.csproj" ]]; then
  echo "The external/ProGPU submodule is not initialized. Run git submodule update --init --recursive." >&2
  exit 1
fi

python3 "${progpu_root}/eng/progpu-prepare-framework-sources.py"

python3 "${repo_root}/eng/tests/test_dx12_sdk.py" --dotnet "${repo_root}/eng/common/dotnet.sh"
python3 "${repo_root}/eng/tests/test_sdk_languages.py" --dotnet "${repo_root}/eng/common/dotnet.sh"
python3 -B "${repo_root}/eng/tests/test_native_drawing_source_assets.py" \
  --dotnet "${repo_root}/eng/common/dotnet.sh" \
  --runtime-root "${progpu_root}/artifacts/progpu-native/package"

echo "Building canonical System.Windows.Forms source graph."
"${repo_root}/eng/common/dotnet.sh" build \
  "${repo_root}/src/System.Windows.Forms/System.Windows.Forms.csproj" \
  --configuration "${configuration}" \
  --nologo

echo "Building canonical System.Windows.Forms against source-built ProGPU System.Drawing."
"${repo_root}/eng/common/dotnet.sh" build \
  "${repo_root}/src/System.Windows.Forms/System.Windows.Forms.csproj" \
  --configuration "${configuration}" \
  --nologo \
  -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:LibreWinFormsReferenceMode=Project

echo "Testing typed platform contracts and the ProGPU/Silk.NET loop foundation."
run_test_project \
  "${repo_root}/src/LibreWinForms.Platform/tests/LibreWinForms.Platform.Tests.csproj" \
  50
run_test_project \
  "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  218
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuHeaderReferenceTests*' \
  --minimum-expected-tests 13 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuScrollTrackReferenceTests*' \
  --minimum-expected-tests 52 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuScrollIdleReferenceTests*' \
  --minimum-expected-tests 18 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*Dx12CompilerOptionsTests*' \
  --minimum-expected-tests 5 --fail-skips on --timeout 60s
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*NativePointerInputTests*' \
  --minimum-expected-tests 44 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuPointerDragCancellationTests*' \
  --minimum-expected-tests 24 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuDragDropLifetimeTests*' \
  --minimum-expected-tests 18 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*NativeWindowRetirementQueueTests*' \
  --filter-class '*NativeModalWindowLifetimeTests*' \
  --minimum-expected-tests 49 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*WindowRenderBoundaryTests*' \
  --minimum-expected-tests 10 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuTextMarginTests*' \
  --minimum-expected-tests 17 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuSingleLineHeightTests*' '*ProGpuTextMeasurementHeightTests*' \
  --minimum-expected-tests 39 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ProGpuPopupSurfaceServiceTests*' \
  --minimum-expected-tests 10 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*NativePopupAdmissionTests*' \
  --minimum-expected-tests 24 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*NativeCharacter*' \
  --minimum-expected-tests 28 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/LibreWinForms.ProGPU/tests/LibreWinForms.ProGPU.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*NativeWindowGeometryServiceTests*' \
  --minimum-expected-tests 10 --fail-skips on --timeout 10m

echo "Testing original application configuration generation and explicit SDK ownership."
generator_tests="${repo_root}/src/System.Windows.Forms.Analyzers.CSharp/tests/UnitTests/System.Windows.Forms.Analyzers.CSharp.Tests.csproj"
"${repo_root}/eng/common/dotnet.sh" build "${generator_tests}" \
  --configuration "${configuration}" --nologo -t:Rebuild \
  -p:NetCurrent="${portable_net_current}" -p:MicrosoftNETCoreAppRefPackageVersion=
"${repo_root}/eng/common/dotnet.sh" run --project "${generator_tests}" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" -- \
  --filter-class '*ApplicationConfigurationGeneratorTests*' \
  --minimum-expected-tests 42 --fail-skips on --timeout 10m

echo "Testing unchanged canonical Application.Run(Form) against a typed headless backend."
run_test_project \
  "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  959 \
  -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:LibreWinFormsReferenceMode=Project
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableListView*' \
  --minimum-expected-tests 13 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableScrollBarPointer*' \
  --minimum-expected-tests 28 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableScrollBarRepeat*' \
  --minimum-expected-tests 21 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableScrollBarVisualState*' \
  --minimum-expected-tests 6 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePaintGraphics*' \
  --minimum-expected-tests 7 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableSolidBorder*' \
  --minimum-expected-tests 8 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePointerWindowRetirement*' \
  --minimum-expected-tests 4 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePointerRetirementCallback*' \
  --minimum-expected-tests 4 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*NativeScrollBar_*' \
  --minimum-expected-tests 33 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableScrollBarPaint*' \
  --minimum-expected-tests 99 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableDragSourceWindow*' '*PortableDragWithoutNativeWindow*' \
  --minimum-expected-tests 3 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePointerReentrancy*' \
  --minimum-expected-tests 26 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableCrossWindowHover*' \
  --minimum-expected-tests 12 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePointerCancellation*' \
  --minimum-expected-tests 15 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortablePointerBoundary*' \
  --minimum-expected-tests 17 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*NativePointerProvider*' \
  --minimum-expected-tests 24 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableTextPointerOrder*' \
  --minimum-expected-tests 16 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableWindowUICues*' \
  --minimum-expected-tests 9 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableTextBoxFrame*' \
  --minimum-expected-tests 37 --fail-skips on --timeout 2m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*CanonicalMenuHover*' \
  --minimum-expected-tests 8 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*SubmenuCommand*' \
  --minimum-expected-tests 9 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-class '*TextRendererMarginPolicyTests*' \
  --minimum-expected-tests 9 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableToolTipCoordinateMode*' \
  --minimum-expected-tests 4 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*PortableToolTipTextMargins*' \
  --minimum-expected-tests 4 --fail-skips on --timeout 10m
"${repo_root}/eng/common/dotnet.sh" run \
  --project "${repo_root}/src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj" \
  --configuration "${configuration}" --no-build -p:NetCurrent="${portable_net_current}" \
  -p:LibreWinFormsUseProGpuSystemDrawing=true -p:LibreWinFormsReferenceMode=Project -- \
  --filter-method '*CanonicalContextPointer*' \
  --minimum-expected-tests 19 --fail-skips on --timeout 10m

echo "Verifying ProGPU System.Drawing API debt and focused quality gates."
(
  cd "${progpu_root}"
  ./eng/progpu-verify-system-drawing-api.sh
  if [[ "${LIBREWINFORMS_DRAWING_TRACE:-0}" == "1" && "${configuration}" == "Release" ]]; then
    # The pinned wrapper runs the full unfiltered Release suite exactly once.
    # Additional method metadata is diagnostic admission, not an allocation sample.
    python3 eng/progpu-test-system-drawing.py --project "${drawing_tests}" \
      --output "${repo_root}/artifacts/system-drawing-quality" \
      --require-method System.Drawing.Common.Tests.MetafileParserTests \
      WarmedEnumerationDoesNotAllocatePerRecordPayloads
  else
    if [[ "${LIBREWINFORMS_DRAWING_TRACE:-0}" == "1" ]]; then
      echo "Drawing trace disabled: the pinned collector supports Release; preserving ${configuration} tests."
    fi
    dotnet test "${drawing_tests}" -p:ProGpuSourceRoot="${progpu_root}/" \
      --configuration "${configuration}" \
      --nologo
  fi
)

echo "Verifying the retired Portable comparison vectors remain canonically owned."
"${repo_root}/eng/librewinforms-verify-portable-vector-manifest.sh"

echo "Source-first validation succeeded."
