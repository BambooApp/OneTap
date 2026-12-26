#!/bin/bash
# ./release.sh 1.2.0  -> builds that version and lays out the files OneTap looks for. Then commit and push to main.
set -e; cd "$(dirname "$0")"; V=$1; [[ $V =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "usage: release.sh X.Y.Z"; exit 1; }
sed -i -E "s#(<Version Condition[^>]*>)[^<]*#\1$V#" OneTap.csproj
rm -rf obj bin; dotnet build -c Release -v q -nologo
mkdir -p versions; cp bin/Release/net48/OneTap.exe "versions/OneTap-$V.exe"; cp bin/Release/net48/OneTap.exe OneTap.exe
echo "$V $(sha256sum OneTap.exe | cut -d' ' -f1)" > latest.txt; cat latest.txt
