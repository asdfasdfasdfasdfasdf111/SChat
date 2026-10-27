#!/usr/bin/env bash
# Build, install and launch mango chat on the connected device/emulator.
set -euo pipefail
cd "$(dirname "$0")"

if [ -z "${JAVA_HOME:-}" ] && [ -d "/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home" ]; then
  export JAVA_HOME="/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home"
fi

./gradlew :app:installDebug

ADB="${ANDROID_HOME:-$HOME/Library/Android/sdk}/platform-tools/adb"
"$ADB" shell am force-stop com.mango.chat || true
"$ADB" shell am start -n com.mango.chat/.MainActivity
