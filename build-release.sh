#!/bin/sh
cd "$(dirname "$0")"
rm -rf bin obj
dotnet publish SurfPlay.csproj -f net10.0-android -c Release -p:AndroidPackageFormat=apk || exit 1
f=$(find bin/Release -name '*-Signed.apk' | head -1)
if [ -z "$f" ]; then echo "ERROR: no -Signed.apk produced (signing did not run). Do not install the unsigned com.personal.surfplay.apk"; exit 1; fi
cp "$f" SurfPlay-release-signed.apk
echo "INSTALL THIS FILE ONLY: $(pwd)/SurfPlay-release-signed.apk"
