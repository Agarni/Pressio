#!/usr/bin/env bash
# Gera e valida o IPA de desenvolvimento antes da reassinatura pelo AltStore.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ -n "${XCODE_DEV_DIR:-}" ]]; then
  export DEVELOPER_DIR="${XCODE_DEV_DIR%/Contents/Developer}/Contents/Developer"
elif [[ -z "${DEVELOPER_DIR:-}" && -d /Applications/Xcode_26.6.app ]]; then
  export DEVELOPER_DIR=/Applications/Xcode_26.6.app/Contents/Developer
fi
XCODE_VERSION=$(xcodebuild -version)
XCODE_VERSION=${XCODE_VERSION%%$'\n'*}
if [[ "$XCODE_VERSION" != "Xcode 26.6" && "$XCODE_VERSION" != "Xcode 26.6."* ]]; then
  echo "Selecione o Xcode 26.6 com XCODE_DEV_DIR (ex.: /Applications/Xcode_26.6.app)." >&2
  exit 1
fi

CONFIG="${CONFIG:-Release}"
BUNDLE_ID=agarnidev.Pressio
OUT="$PWD/Pressio.iOS/bin/AltStore"
mkdir -p "$OUT"
WORK=$(mktemp -d "$OUT/.build.XXXXXX")
trap 'rm -rf "$WORK"' EXIT

# O AltStore acrescenta o sufixo da equipe. Para a primeira assinatura,
# selecione apenas o identificador original e o perfil compatível mais duradouro.
PROFILE=$(python3 - "$BUNDLE_ID" <<'PY'
import datetime, hashlib, pathlib, plistlib, re, shutil, subprocess, sys

library = pathlib.Path.home() / "Library"
profiles = library / "MobileDevice/Provisioning Profiles"
xcode = library / "Developer/Xcode/UserData/Provisioning Profiles"
identities = subprocess.check_output(["security", "find-identity", "-v", "-p", "codesigning"], text=True)
keys = set(re.findall(r'([A-F0-9]{40}) "Apple Development:', identities))
valid = []
for folder in (profiles, xcode):
    for path in folder.glob("*.mobileprovision"):
        result = subprocess.run(["security", "cms", "-D", "-i", path], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        if result.returncode:
            continue
        profile = plistlib.loads(result.stdout)
        ent = profile["Entitlements"]
        if ent.get("application-identifier") != profile["ApplicationIdentifierPrefix"][0] + "." + sys.argv[1]:
            continue
        if not ent.get("get-task-allow") or ent.get("com.apple.developer.healthkit") is not True:
            continue
        if profile["ExpirationDate"] <= datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None):
            continue
        if any(hashlib.sha1(cert).hexdigest().upper() in keys for cert in profile["DeveloperCertificates"]):
            valid.append((profile["ExpirationDate"], profile["UUID"], path))
if not valid:
    sys.exit(f"Sem perfil válido para {sys.argv[1]} com HealthKit e certificado Apple Development local. Renove no Xcode conforme AGENTS.md.")
expires, uuid, source = max(valid)
profiles.mkdir(parents=True, exist_ok=True)
target = profiles / (uuid + ".mobileprovision")
if source != target:
    shutil.copyfile(source, target)
print(f">> Perfil {uuid} válido até {expires} UTC", file=sys.stderr)
print(uuid)
PY
)

echo ">> Publicando Pressio ($CONFIG, ios-arm64) com HealthKit..."
dotnet publish Pressio.iOS/Pressio.iOS.csproj -c "$CONFIG" -f net10.0-ios -r ios-arm64 \
  -p:CodesignKey="Apple Development" -p:CodesignProvision="$PROFILE" \
  -p:EnableCodeSigning=true -p:BuildIpa=true -p:IpaPackagePath="$WORK/Pressio.ipa"

# Confira o pacote efetivamente entregue, sem recorrer a IPAs de builds anteriores.
ditto -xk "$WORK/Pressio.ipa" "$WORK"
APP="$WORK/Payload/Pressio.iOS.app"
codesign --verify --deep --strict "$APP"
codesign -d --entitlements - --xml "$APP" > "$WORK/assinatura.plist"
cmp "$APP/embedded.mobileprovision" "$HOME/Library/MobileDevice/Provisioning Profiles/$PROFILE.mobileprovision"
if [[ "$(/usr/libexec/PlistBuddy -c 'Print :com.apple.developer.healthkit' "$WORK/assinatura.plist")" != true ||
      "$(plutil -extract CFBundleIdentifier raw "$APP/Info.plist")" != "$BUNDLE_ID" ]]; then
  echo "O IPA não contém a assinatura HealthKit ou o Bundle ID esperado." >&2
  exit 1
fi

mv "$WORK/Pressio.ipa" "$OUT/Pressio-HealthKit.ipa"
echo ">> IPA assinado e validado: $OUT/Pressio-HealthKit.ipa"
