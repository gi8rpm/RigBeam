#!/bin/sh
# Builds RigBeam.exe on Linux with Mono's compiler. On Windows use build.bat instead.
# NETREF must be the .NET Framework 4.5 reference assemblies (https://github.com/mono/reference-assemblies, v4.5).
# Mono's own libraries keep some types in other files, and an exe built with those fails on Windows.
set -e
cd "$(dirname "$0")"; mkdir -p build
: "${NETREF:?set NETREF to the v4.5 reference assembly folder}"
REFS="-nostdlib -noconfig"
for r in mscorlib System System.Core System.Drawing System.Windows.Forms System.Xml; do REFS="$REFS -r:$NETREF/$r.dll"; done
[ -f assets/RigBeam.ico ] || python3 assets/icon.py assets/RigBeam.ico
if command -v x86_64-w64-mingw32-windres >/dev/null; then
  (cd src && x86_64-w64-mingw32-windres --preprocessor=gcc --preprocessor-arg=-E --preprocessor-arg=-xc --preprocessor-arg=-DRC_INVOKED app.rc -O res -o app.res)
fi
mcs -langversion:5 -target:winexe -platform:anycpu -optimize+ $DEFINE -win32res:src/app.res -out:build/RigBeam.exe $REFS src/*.cs
cp src/RigBeam.exe.config build/
mcs -langversion:5 -out:build/Tests.exe $REFS tests/Tests.cs src/RcuProtocol.cs src/RcuTransport.cs src/FollowLogic.cs src/Config.cs src/Hamlib.cs src/OmniRig.cs src/Engine.cs src/Updater.cs src/Version.cs
mcs -langversion:5 -out:build/FakeOmniRig.exe $REFS tests/FakeOmniRig.cs
