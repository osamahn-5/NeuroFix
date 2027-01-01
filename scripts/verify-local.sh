#!/usr/bin/env bash
# تحقق محلي كامل بلا دقائق GitHub Actions (بيئة لينكس للوكيل).
# - يبني كل المشاريع ما عدا NeuroFix.App (مترجم XAML الخاص بـ WinUI يعمل على ويندوز فقط).
# - يشغّل اختبارات المشاريع متعددة المنصات + اختبارات المختبر.
# - مشاريع net10.0-windows تُبنى للتحقق من الترجمة؛ اختباراتها التي تستدعي واجهات ويندوز لا تعمل على لينكس.
# - يشغّل اختبارات السيرفر واللوحة (Node).
set -euo pipefail
cd "$(dirname "$0")/.."
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if ! command -v dotnet >/dev/null; then
  curl -sSL -o /tmp/dotnet-install.sh https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh
  bash /tmp/dotnet-install.sh --jsonfile global.json --install-dir "$HOME/.dotnet"
fi
W="-p:EnableWindowsTargeting=true"
echo "== بناء (كل المشاريع عدا App)"
for p in $(git ls-files 'src/*.csproj' 'tools/*.csproj' 'lab/*.csproj' 'tests/*.csproj' | grep -v 'NeuroFix.App/'); do
  dotnet build "$p" -c Release $W -nologo -v q | grep -E " error |warn" && { echo "فشل بناء $p"; exit 1; } || true
done
echo "== اختبارات"
for t in Cloud Core Data PackSigner Presentation Lab Sections.Repair; do
  dotnet test "tests/NeuroFix.$t.Tests/NeuroFix.$t.Tests.csproj" -c Release $W --no-build -nologo 2>&1 | grep -E "Passed!|Failed!|error" 
done
echo "== السيرفر"; (cd server && npm ci --silent && npx tsc --noEmit && npm test --silent 2>&1 | tail -3)
echo "== اللوحة"; (cd admin && npm ci --silent && npm run build --silent >/dev/null && npm test --silent 2>&1 | tail -3)
echo "تم التحقق المحلي."
