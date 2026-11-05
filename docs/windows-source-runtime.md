# Source Windows runtime selection

Project applications and Drawing source tests use the exact qualified ProGPU
producer's owned Windows WebGPU runtime when that producer exposes the Windows
runtime staging contract. `LibreWinForms.WindowsRuntime.props` prepares the root
before the existing shared Backend import; the native runtime target imports the
Windows target itself only when the shared Xlib path did not already do so.
`ProGpuWgpuWindowsSourceRuntimeRoot` remains an explicit caller override, with
`ProGpuWgpuWindowsRuntimeRoot` and the producer's standard artifact path as defaults.

Backend owns `wgpu_native.dll`, its build and Windows runtime receipts, and the
five original license notices. The Forms raw native artifact selection excludes
only those eight top-level members for `win-x64` and `win-arm64`. Renderer libraries,
private files, other platforms and the source artifact itself remain intact. The
producer target selects the owned files and preserves its portable `runtimes/`
layout or explicit-RID executable-root layout. This selection does not enable
DXC or change the caller's compiler choice.

A new-capability Windows executable or test fails before build if its selected
DLL or receipt is missing. A portable executable on Windows requires both Windows
RID pairs. Non-Windows portable builds do not require Windows payloads at this
boundary; ordinary libraries, Package mode, disabled source Drawing and the older
qualified producer retain their existing behavior. The presence guard is not
provenance validation: qualified staging independently verifies original package
identity, source commit, complete payload inventory and producer hashes before
publishing those files.

`eng/tests/test_windows_source_runtime.py` exercises the actual Forms import and
ownership boundary using metadata-only producer recorders and inert payload
names. It runs on all three CI hosts so the portable guard is exercised against
the actual Windows host, without spoofing an OS or loading a native library.
These controls do not qualify a new producer, native rendering, packages or
original application pixels. The existing ProGPU pin remains unchanged.

CI and Release stage through immutable LibreWPF helper commit
`a181a056c271912667aa14b4a8eccbbc0fe234a1`. The seven arguments retain the original
ProGPU commit, native, optional DX12 and Xlib destinations and add the Windows
destination, the exact producer source root and the Dawn companion destination.
The helper verifies committed
capability and unchanged verifier inputs, accepts legacy producers only when no
Windows payload is published, and validates new payloads with the producer's
own verifier before publication. Release uses this helper independently of the
selected canonical WPF source ref, including older-tag recovery. The Windows
theme source job stages only when its selected producer declares this capability;
its original no-input fixture and deadlines are unchanged.

This helper serializes Linux package inventory names with forward slashes on
every host. Windows path separators therefore cannot reject the same valid
two-architecture payload; exact member sets, original hashes, producer receipts
and ELF checks remain required. The producer pin and canonical WPF source are
independent of this staging-only correction.

## Dawn companion publication

Every package-producing CI and release job explicitly sets
`ProGpuIncludeDawnSystemWarp=true` and uses the same staged payload root. Merely
staging files is insufficient: the producer intentionally defaults this optional
publication property to false. The helper selects the Dawn package from the same
whole-successful producer archive and version as the other native packages.

Both Windows architectures must retain their original companion DLL, receipt and
Dawn license. The exact clean producer's verifier validates all six files before
atomic staging. Missing or extra files, mismatched source identity and invalid
receipts reject rather than producing an incomplete companion package. Ordinary
source-test renderer selection remains unchanged.

After packing and before copying packages into the consumer feed,
`eng/librewinforms-verify-dawn-package.py` compares the actual six archived paths
and bytes against that verified staging root. Duplicate, missing, extra, nested
or changed members fail this boundary. The same stage runs the exact producer's
DXC package verifier on the separately packed optional compiler package, including
its original flat notice paths. Nine rejection/invocation controls
use inert fixtures; the independent actual-project payload-only pack control also
retains all six original files exactly. Neither control qualifies managed package
compilation or application execution.

Forms build 41982945637 passed all twelve checks, but its downstream Dawn package
contained none of these six files. That archive remains failed package evidence;
green CI alone did not qualify its payload. The original 72-case text comparison
and application gates require the corrected complete package closure and remain
independent of the staging invocation controls.
