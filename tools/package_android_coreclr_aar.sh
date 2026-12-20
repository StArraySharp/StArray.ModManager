#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
workspace_root="$PWD"

sdk_args=()
if [[ -n "${ANDROID_SDK_DIRECTORY:-}" ]]; then
  sdk_args+=("-p:AndroidSdkDirectory=$ANDROID_SDK_DIRECTORY")
fi
if [[ -n "${JAVA_SDK_DIRECTORY:-}" ]]; then
  sdk_args+=("-p:JavaSdkDirectory=$JAVA_SDK_DIRECTORY")
fi

app_root=tools/AndroidAarBootstrap
app_project="$app_root/AndroidAarBootstrap.csproj"
stage_root="$workspace_root/build/android11-aar-preview"
mkdir -p "$stage_root"
stage="$(mktemp -d "$stage_root/staging-XXXXXXXX")"

# Record the resolved Java libraries that the workload supplies to D8.
java_targets="$stage/CollectAarJavaInputs.targets"
cat > "$java_targets" <<'EOF'
<Project>
  <Target Name="CollectAarJavaInputs" AfterTargets="_CompileToDalvik"
          Condition="'$(MSBuildProjectName)' == 'AndroidAarBootstrap'">
    <ItemGroup>
      <AarJavaInput Include="@(_JavaLibrariesToCompileForApp);@(_AlternativeJarForAppD8)" />
    </ItemGroup>
    <WriteLinesToFile File="$(MSBuildThisFileDirectory)java-inputs.txt"
                      Lines="@(AarJavaInput->Distinct())"
                      Overwrite="true" />
  </Target>
</Project>
EOF
if command -v cygpath >/dev/null; then
  java_targets="$(cygpath -m "$java_targets")"
fi

dotnet publish "$app_project" \
  -c Release -r android-arm64 -p:AndroidPackageFormats=apk \
  "-p:CustomAfterMicrosoftCommonTargets=$java_targets" \
  "${sdk_args[@]}" --nologo -v:minimal

app_obj="$app_root/obj/Release/net11.0-android/android-arm64/android"
app_bin="$app_root/bin/Release/net11.0-android/android-arm64"
apk="$app_bin/com.starray.modmanager.bootstrap-Signed.apk"
aar_manifest="$app_root/AndroidManifest.aar.xml"
java_inputs="$stage/java-inputs.txt"
aar="$workspace_root/artifacts/android/StArray.ModManager.Android.net11-coreclr-arm64.aar"

for required in "$apk" "$java_inputs" "$aar_manifest"; do
  [[ -s "$required" ]] || { echo "Required AAR input is missing or empty: $required" >&2; exit 1; }
done
[[ -f "$app_obj/bin/classes/com/starray/modmanager/AndroidEglSmmBridge.class" ]] || {
  echo "The Java Callable Wrapper for AndroidEglSmmBridge was not generated." >&2
  exit 1
}

mkdir -p "$stage/classes" "$stage/jni/arm64-v8a" "$stage/assets/starray-modmanager/managed" "$(dirname "$aar")"
cp "$aar_manifest" "$stage/AndroidManifest.xml"
cp -a "$app_obj/bin/classes/." "$stage/classes/"
while IFS= read -r java_jar; do
  java_jar="${java_jar%$'\r'}"
  if command -v cygpath >/dev/null; then
    java_jar="$(cygpath -u "$java_jar")"
  fi
  unzip -nq "$java_jar" '*.class' -d "$stage/classes"
done < "$java_inputs"
jar --create --file "$stage/classes.jar" -C "$stage/classes" .

unzip -oq "$apk" 'lib/arm64-v8a/*.so' -d "$stage/apk"
cp "$stage/apk/lib/arm64-v8a/"*.so "$stage/jni/arm64-v8a/"
for managed in "$app_bin"/*.dll "$app_bin"/*.deps.json "$app_bin"/*.runtimeconfig.json; do
  [[ -f "$managed" ]] && cp "$managed" "$stage/assets/starray-modmanager/managed/"
done

temporary_aar="$aar.tmp"
(cd "$stage" && zip -X -qr "$temporary_aar" AndroidManifest.xml classes.jar assets jni)
mv -f "$temporary_aar" "$aar"
unzip -t "$aar"
echo "Created $aar"
echo "Entries:"
unzip -Z1 "$aar"
