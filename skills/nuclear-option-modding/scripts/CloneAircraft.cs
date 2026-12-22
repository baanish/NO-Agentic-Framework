// CloneAircraft: clone a stock Nuclear Option aircraft into a new Blueprinter mod, callable from Unity batch mode.
// Verified against Blueprinter Editor 0.1.3 (com.nikkorap.blueprinter, commit e441cd7) with its runtime mod 2.1.1,
// game 0.34.6, Unity 2022.3.62f2.
// Compiles against Blueprinter Editor 0.2.0 (commit 3dd5628) and Unity 6000.3.28f1; not yet run there.
//
// Copy this file into Assets/Editor/ of a Blueprinter project whose setup is complete (BlueprinterBatch.Verify), then:
//   Clone  -cloneDonor <stock aircraft jsonKey, e.g. CAS1> -cloneKey <new jsonKey> -cloneName <display name>
//          -cloneMod <folder name under Assets/Blueprinter/Mods> [-cloneColliders relink|copy]
//
//   Unity -batchmode -quit -projectPath <project> -executeMethod CloneAircraftTool.CloneAircraft.Clone <args> -logFile <log>
//   then BlueprinterBatch.BuildMod -bpMod <the same folder> -bpOut <folder for the .nobp>
//
// A clone is the donor's prefab, AircraftDefinition and AircraftParameters copied into the mod folder, with the new key and
// name, pointing at each other instead of the donor. Every other reference stays a _donotship placeholder that Blueprinter
// relinks to the stock asset at load, so the clone ships no stock asset. It also gets:
//   - an OpAddAircraftToHangars op naming every stock hangar whose availableAircraft holds the donor;
//   - a livery list of its own. Stock liveries are Addressables an AssetRipper export does not contain, and Blueprinter only
//     builds AssetReferences to assets inside the mod, so the donor's list cannot be kept. The clone gets one LiveryData per
//     faction in the donor's list, whose Texture is the placeholder the donor's materials hold in _Livery (relinked at load,
//     never shipped). A list whose entries are all LiveryData in the mod is the caller's and is left as it is; when the donor's
//     materials hold no _Livery texture, Clone fails until the caller authors such a list.
// Two siblings with one name in the donor (the CAS1 has two "cannon" objects) are named apart in the clone, since Blueprinter
// relinks by path and would leave the second one's references null.
// -cloneColliders relink (default) leaves MeshCollider meshes as placeholders like everything else. copy puts copies of the
// donor's collider meshes in <mod>/StockColliderMeshes_TestOnly: those are stock game assets, so a build made with it is a
// test build and must never be released. Running relink again repoints the colliders and deletes that folder.
//
// Rerunning on an existing clone keeps its assets and any edits to them, and only reapplies what is listed above; a run with
// nothing to change writes nothing. Progress lines start with [clone]. Every problem throws with what to fix, after the clone
// is checked for any reference that Blueprinter would patch back to the donor's own prefab, definition or parameters.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace CloneAircraftTool
{
    public static class CloneAircraft
    {
        const string Tag = "[clone] ";
        const string DefinitionTypes = "t:AircraftDefinition t:BuildingDefinition t:ShipDefinition";
        const string LiveryFolderName = "Liveries";
        const string TestColliderFolderName = "StockColliderMeshes_TestOnly";
        const string LiveryTextureProperty = "_Livery";
        const string GlossinessProperty = "_Glossiness";

        class Donor
        {
            public ScriptableObject Definition;
            public ScriptableObject Parameters;
            public GameObject Prefab;
            public string PrefabPath;
        }

        class CloneAssets
        {
            public string Folder;
            public ScriptableObject Definition;
            public ScriptableObject Parameters;
            public GameObject Prefab;
        }

        static int changes;
        static bool prefabChanged;

        public static void Clone()
        {
            var donorKey = Arg("-cloneDonor", "<stock aircraft jsonKey, e.g. CAS1>");
            var key = Arg("-cloneKey", "<new jsonKey>");
            var displayName = Arg("-cloneName", "<new display name>");
            var mod = Arg("-cloneMod", "<folder name under " + BlueprinterSettings.ModRootFolder + ">");
            var colliders = Arg("-cloneColliders", null) ?? "relink";
            Require(colliders == "relink" || colliders == "copy", $"-cloneColliders '{colliders}' is not relink or copy");
            Require(key != donorKey, "-cloneKey must differ from -cloneDonor");
            Require(BlueprinterAssets.SanitizeFileName(mod) == mod && !mod.Contains("/"), $"-cloneMod '{mod}' is not a plain folder name");
            Require(BlueprinterAssets.SanitizeFileName(key) == key, $"-cloneKey '{key}' must be usable as a file name");

            RequireSetup();
            changes = 0;
            prefabChanged = false;
            var donor = FindDonor(donorKey);
            var folder = BlueprinterAssets.GetModFolderPath(mod);
            RequireKeyFree(key, folder);
            Log($"cloning {donorKey} ({donor.PrefabPath}) into {folder} as {key} '{displayName}'");

            var clone = CopyDonor(donor, folder, key, mod, displayName);
            SetIdentity(clone, key, displayName);
            NameSiblingsApart(clone);
            RemapDonorReferences(donor, clone);
            SetColliders(donor, clone, colliders == "copy");
            SetLiveries(donor, clone, key);
            SetHangarOp(donor, clone, key);
            Save(clone);

            Validate(donor, clone, key);
            Log(changes == 0 ? "clone already up to date; nothing written" : $"{changes} change(s) written");
            Log($"next: BlueprinterBatch.BuildMod -bpMod {mod} -bpOut <folder>");
        }

        static Donor FindDonor(string donorKey)
        {
            var matches = FindDefinitions(BlueprinterSettings.GameAssetRootFolder)
                .Where(d => d.key == donorKey && d.asset.GetType().Name == "AircraftDefinition").ToList();
            if (matches.Count == 0)
            {
                var known = FindDefinitions(BlueprinterSettings.GameAssetRootFolder).Where(d => d.asset.GetType().Name == "AircraftDefinition").Select(d => d.key).OrderBy(k => k, StringComparer.Ordinal);
                throw new ArgumentException($"no stock AircraftDefinition has jsonKey '{donorKey}'; stock aircraft: {string.Join(", ", known)}");
            }
            Require(matches.Count == 1, $"{matches.Count} stock definitions have jsonKey '{donorKey}': {string.Join(", ", matches.Select(m => m.path))}");

            var definition = (ScriptableObject)matches[0].asset;
            var so = new SerializedObject(definition);
            var prefab = so.FindProperty("unitPrefab")?.objectReferenceValue as GameObject;
            var parameters = so.FindProperty("aircraftParameters")?.objectReferenceValue as ScriptableObject;
            Require(prefab != null && parameters != null, $"{matches[0].path} has no unitPrefab or aircraftParameters; reimport game assets");
            var prefabPath = AssetDatabase.GetAssetPath(prefab);
            Require(BlueprinterAssets.IsGameAssetPath(prefabPath) && BlueprinterAssets.IsGameAssetPath(AssetDatabase.GetAssetPath(parameters)),
                $"{donorKey}'s prefab or parameters are not _donotship placeholders");
            return new Donor { Definition = definition, Parameters = parameters, Prefab = prefab, PrefabPath = prefabPath };
        }

        static void RequireKeyFree(string key, string folder)
        {
            var taken = FindDefinitions(BlueprinterSettings.GameAssetRootFolder, BlueprinterSettings.ModRootFolder)
                .Where(d => d.key == key && !BlueprinterAssets.IsPathUnder(d.path, folder)).Select(d => d.path).ToList();
            Require(taken.Count == 0, $"jsonKey '{key}' is already used by {string.Join(", ", taken)}; pick another -cloneKey");
        }

        static CloneAssets CopyDonor(Donor donor, string folder, string key, string mod, string displayName)
        {
            BlueprinterAssets.EnsureFolder(folder);
            var modInfo = BlueprinterAssets.ToAbsolutePath(folder + "/" + BlueprinterSettings.ModInfoFileName);
            if (!File.Exists(modInfo))
            {
                ModInfo.Save(mod, displayName, ModInfo.DefaultVersion);
                AssetDatabase.ImportAsset(folder + "/" + BlueprinterSettings.ModInfoFileName);
                Changed($"wrote {BlueprinterSettings.ModInfoFileName} ('{displayName}' {ModInfo.DefaultVersion})");
            }

            return new CloneAssets
            {
                Folder = folder,
                Prefab = (GameObject)CopyIfMissing(donor.Prefab, folder + "/" + key + ".prefab"),
                Definition = (ScriptableObject)CopyIfMissing(donor.Definition, folder + "/" + key + ".asset"),
                Parameters = (ScriptableObject)CopyIfMissing(donor.Parameters, folder + "/" + key + "Parameters.asset"),
            };
        }

        static UnityEngine.Object CopyIfMissing(UnityEngine.Object source, string path)
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing == null)
            {
                Require(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path), $"could not copy {AssetDatabase.GetAssetPath(source)} to {path}");
                existing = AssetDatabase.LoadMainAssetAtPath(path);
                Changed($"copied {AssetDatabase.GetAssetPath(source)} to {path}");
            }
            Require(existing != null && existing.GetType() == source.GetType(),
                $"{path} holds a {existing?.GetType().Name ?? "nothing loadable"}, not a {source.GetType().Name}; move it out of the mod folder");
            return existing;
        }

        static void SetIdentity(CloneAssets clone, string key, string displayName)
        {
            Rename(clone.Definition, key);
            Rename(clone.Parameters, key + "Parameters");
            Rename(clone.Prefab, key);

            var so = new SerializedObject(clone.Definition);
            SetString(so, "jsonKey", key);
            SetString(so, "unitName", displayName);
            SetReference(so, "unitPrefab", clone.Prefab);
            SetReference(so, "aircraftParameters", clone.Parameters);
            Apply(so, clone.Definition);
        }

        // Points every reference to the donor's own prefab (or anything inside it), definition or parameters at the clone's.
        // Blueprinter relinks a stock reference by the object's path from the prefab root (Transform.Find), which reaches only
        // the first of two siblings with one name. The second keeps null references: a stock gun under a repeated name throws
        // in Gun.Awake, and the exception ends the aircraft's initialization, so it spawns unable to fly.
        static void NameSiblingsApart(CloneAssets clone)
        {
            foreach (var parent in clone.Prefab.GetComponentsInChildren<Transform>(true))
            {
                var names = new HashSet<string>(parent.Cast<Transform>().Select(child => child.name));
                var kept = new HashSet<string>();
                foreach (Transform child in parent)
                {
                    if (kept.Add(child.name))
                        continue;
                    var original = child.name;
                    var number = 2;
                    while (!names.Add($"{original}_{number}"))
                        number++;
                    child.name = $"{original}_{number}";
                    kept.Add(child.name);
                    EditorUtility.SetDirty(child.gameObject);
                    prefabChanged = true;
                    Changed($"{Describe(parent)}: a second child named {original} is now {child.name}, so its references can be relinked");
                }
            }
        }

        static void RemapDonorReferences(Donor donor, CloneAssets clone)
        {
            foreach (var target in CloneObjects(clone))
            {
                var so = new SerializedObject(target);
                var property = so.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference || !IsDonorObject(donor, property.objectReferenceValue))
                        continue;
                    var mapped = MapToClone(donor, clone, property.objectReferenceValue);
                    if (mapped == null)
                        continue;
                    property.objectReferenceValue = mapped;
                    Changed($"{Describe(target)}.{property.propertyPath} now points at the clone's {mapped.name}");
                }
                Apply(so, target);
            }
        }

        static UnityEngine.Object MapToClone(Donor donor, CloneAssets clone, UnityEngine.Object value)
        {
            if (value == donor.Definition)
                return clone.Definition;
            if (value == donor.Parameters)
                return clone.Parameters;

            var gameObject = value as GameObject ?? (value as Component)?.gameObject;
            if (gameObject == null)
                return null;
            var path = AnimationUtility.CalculateTransformPath(gameObject.transform, donor.Prefab.transform);
            var counterpart = path.Length == 0 ? clone.Prefab.transform : clone.Prefab.transform.Find(path);
            if (counterpart == null)
                return null;
            if (value is GameObject)
                return counterpart.gameObject;

            var index = Array.IndexOf(gameObject.GetComponents(value.GetType()), value);
            var candidates = counterpart.GetComponents(value.GetType());
            return index >= 0 && index < candidates.Length ? candidates[index] : null;
        }

        static void SetColliders(Donor donor, CloneAssets clone, bool copy)
        {
            var testFolder = clone.Folder + "/" + TestColliderFolderName;
            var donorMeshes = new Dictionary<(string, int), Mesh>();
            foreach (var collider in donor.Prefab.GetComponentsInChildren<MeshCollider>(true))
                donorMeshes[ColliderSlot(collider, donor.Prefab)] = collider.sharedMesh;

            var copies = new Dictionary<Mesh, Mesh>();
            int relinked = 0, copied = 0, other = 0;
            foreach (var collider in clone.Prefab.GetComponentsInChildren<MeshCollider>(true))
            {
                if (!donorMeshes.TryGetValue(ColliderSlot(collider, clone.Prefab), out var stock) || stock == null)
                    continue;
                var current = collider.sharedMesh;
                var currentPath = current == null ? null : AssetDatabase.GetAssetPath(current);
                if (current != stock && !BlueprinterAssets.IsPathUnder(currentPath, testFolder))
                {
                    other++;
                    Log($"left {Describe(collider)} alone: its mesh {currentPath ?? "(none)"} is not the donor's");
                    continue;
                }

                Mesh wanted = stock;
                if (copy)
                {
                    if (!copies.TryGetValue(stock, out wanted))
                        copies[stock] = wanted = CopyColliderMesh(stock, testFolder, copies.Values);
                    copied++;
                }
                else
                {
                    relinked++;
                }

                var so = new SerializedObject(collider);
                SetReference(so, "m_Mesh", wanted);
                Apply(so, collider);
            }

            if (!copy && AssetDatabase.IsValidFolder(testFolder))
            {
                Save(clone);
                Require(AssetDatabase.DeleteAsset(testFolder), $"could not delete {testFolder}; delete it before building, it holds stock meshes");
                Changed($"deleted {testFolder}");
            }

            Log(copy
                ? $"colliders: {copied} MeshCollider(s) use stock meshes copied into {testFolder}. TEST ONLY: this mod now ships stock game assets and must not be released"
                : $"colliders: {relinked} MeshCollider(s) keep stock mesh placeholders, relinked at load");
            if (other > 0)
                Log($"colliders: {other} MeshCollider(s) hold meshes of their own and were not touched");
        }

        static Mesh CopyColliderMesh(Mesh stock, string folder, IEnumerable<Mesh> taken)
        {
            BlueprinterAssets.EnsureFolder(folder);
            var name = StripPlaceholder(Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(stock)));
            var takenPaths = new HashSet<string>(taken.Select(AssetDatabase.GetAssetPath), StringComparer.OrdinalIgnoreCase);
            var path = folder + "/" + name + ".asset";
            for (var n = 1; takenPaths.Contains(path); n++)
                path = folder + "/" + name + "_" + n + ".asset";
            return (Mesh)CopyIfMissing(stock, path);
        }

        static (string, int) ColliderSlot(MeshCollider collider, GameObject root)
        {
            return (AnimationUtility.CalculateTransformPath(collider.transform, root.transform),
                Array.IndexOf(collider.GetComponents<MeshCollider>(), collider));
        }

        static void SetLiveries(Donor donor, CloneAssets clone, string key)
        {
            var so = new SerializedObject(clone.Parameters);
            var liveries = so.FindProperty("liveries");
            Require(liveries != null && liveries.isArray, $"{AssetDatabase.GetAssetPath(clone.Parameters)} has no liveries list; the game's AircraftParameters changed");
            if (liveries.arraySize > 0 && Enumerable.Range(0, liveries.arraySize).All(i => IsModLivery(LiveryGuid(liveries.GetArrayElementAtIndex(i)), clone.Folder)))
            {
                Log($"liveries: keeping the {liveries.arraySize} LiveryData of the mod's own already listed");
                return;
            }

            var texture = DonorLiveryTexture(donor, out var glossiness);
            Require(texture != null,
                $"the donor's materials hold no {LiveryTextureProperty} texture to build a livery from; author LiveryData assets in {clone.Folder}, " +
                $"list them in {AssetDatabase.GetAssetPath(clone.Parameters)} liveries, and rerun");

            var factions = new List<UnityEngine.Object>();
            var donorLiveries = new SerializedObject(donor.Parameters).FindProperty("liveries");
            for (var i = 0; i < donorLiveries.arraySize; i++)
            {
                var faction = donorLiveries.GetArrayElementAtIndex(i).FindPropertyRelative("faction").objectReferenceValue;
                if (!factions.Contains(faction))
                    factions.Add(faction);
            }
            if (factions.Count == 0)
                factions.Add(null);

            var folder = clone.Folder + "/" + LiveryFolderName;
            BlueprinterAssets.EnsureFolder(folder);
            if (liveries.arraySize != factions.Count)
            {
                liveries.arraySize = factions.Count;
                Changed($"liveries: list resized to {factions.Count}");
            }
            for (var i = 0; i < factions.Count; i++)
            {
                var factionName = factions[i] == null ? "Any" : new SerializedObject(factions[i]).FindProperty("factionName")?.stringValue ?? factions[i].name;
                var livery = EnsureLivery(folder + "/" + key + "_Default_" + BlueprinterAssets.SanitizeFileName(factionName) + ".asset", texture, glossiness);
                var entry = liveries.GetArrayElementAtIndex(i);
                SetChildString(entry, "name", $"Default ({factionName})");
                SetChildReference(entry, "faction", factions[i]);
                SetChildString(entry, "assetReference.m_AssetGUID", AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(livery)));
                SetChildString(entry, "assetReference.m_SubObjectName", string.Empty);
                SetChildString(entry, "assetReference.m_SubObjectType", string.Empty);
            }
            Apply(so, clone.Parameters);
            Log($"liveries: {factions.Count} LiveryData using stock placeholder {AssetDatabase.GetAssetPath(texture)} (relinked at load, not shipped)");
        }

        static ScriptableObject EnsureLivery(string path, Texture texture, float glossiness)
        {
            var livery = AssetDatabase.LoadMainAssetAtPath(path) as ScriptableObject;
            if (livery == null)
            {
                livery = ScriptableObject.CreateInstance("LiveryData");
                Require(livery != null, "the game assembly has no LiveryData type; reimport game assemblies");
                AssetDatabase.CreateAsset(livery, path);
                Changed($"created {path}");
            }
            Require(livery.GetType().Name == "LiveryData", $"{path} is a {livery.GetType().Name}, not a LiveryData; move it out of the mod folder");

            var so = new SerializedObject(livery);
            SetReference(so, "Texture", texture);
            var gloss = so.FindProperty("Glossiness");
            if (!Mathf.Approximately(gloss.floatValue, glossiness))
            {
                gloss.floatValue = glossiness;
                Changed($"{path} Glossiness = {glossiness}");
            }
            var colors = so.FindProperty("Colors");
            if (colors.arraySize != 0)
            {
                colors.arraySize = 0;
                Changed($"{path} Colors cleared");
            }
            Apply(so, livery);
            return livery;
        }

        // The texture the donor's materials hold in _Livery is the one the stock aircraft wears before a livery loads; the game
        // swaps that slot per livery (UnitPart.SetLivery). The most used one wins when materials disagree.
        static Texture DonorLiveryTexture(Donor donor, out float glossiness)
        {
            var counts = new Dictionary<Texture, int>();
            var gloss = new Dictionary<Texture, float>();
            foreach (var renderer in donor.Prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null)
                        continue;
                    var saved = new SerializedObject(material).FindProperty("m_SavedProperties");
                    var texture = SavedEntry(saved.FindPropertyRelative("m_TexEnvs"), LiveryTextureProperty)?.FindPropertyRelative("m_Texture").objectReferenceValue as Texture;
                    if (texture == null || !BlueprinterAssets.IsGameAssetPath(AssetDatabase.GetAssetPath(texture)))
                        continue;
                    counts.TryGetValue(texture, out var n);
                    counts[texture] = n + 1;
                    gloss[texture] = SavedEntry(saved.FindPropertyRelative("m_Floats"), GlossinessProperty)?.floatValue ?? 0f;
                }
            }

            glossiness = 0f;
            if (counts.Count == 0)
                return null;
            var best = counts.OrderByDescending(kv => kv.Value).First().Key;
            if (counts.Count > 1)
                Log($"liveries: donor materials hold {counts.Count} {LiveryTextureProperty} textures; using {best.name}, on {counts[best]} material slot(s)");
            glossiness = gloss[best];
            return best;
        }

        static SerializedProperty SavedEntry(SerializedProperty list, string name)
        {
            for (var i = 0; list != null && i < list.arraySize; i++)
            {
                var entry = list.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("first").stringValue == name)
                    return entry.FindPropertyRelative("second");
            }
            return null;
        }

        static string LiveryGuid(SerializedProperty entry)
        {
            return entry.FindPropertyRelative("assetReference.m_AssetGUID")?.stringValue;
        }

        static bool IsModLivery(string guid, string folder)
        {
            var path = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
            return BlueprinterAssets.IsPathUnder(path, folder) && AssetDatabase.LoadMainAssetAtPath(path)?.GetType().Name == "LiveryData";
        }

        static void SetHangarOp(Donor donor, CloneAssets clone, string key)
        {
            var wanted = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (var (unitKey, asset, _) in FindDefinitions(BlueprinterSettings.GameAssetRootFolder))
            {
                var prefab = new SerializedObject(asset).FindProperty("unitPrefab")?.objectReferenceValue as GameObject;
                if (prefab == null)
                    continue;
                foreach (var hangar in prefab.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == "Hangar"))
                {
                    var available = new SerializedObject(hangar).FindProperty("availableAircraft");
                    if (available == null || !Enumerable.Range(0, available.arraySize).Any(i => available.GetArrayElementAtIndex(i).objectReferenceValue == donor.Definition))
                        continue;
                    if (!wanted.TryGetValue(unitKey, out var names))
                        wanted[unitKey] = names = new SortedSet<string>(StringComparer.Ordinal);
                    names.Add(StripPlaceholder(hangar.gameObject.name));
                }
            }

            var ops = BlueprinterAssets.GetModAssetPaths(Path.GetFileName(clone.Folder))
                .Select(AssetDatabase.LoadAssetAtPath<OpAddAircraftToHangars>).Where(op => op != null).ToList();
            var existing = ops.FirstOrDefault(op => op.aircraftJsonKey == key) ?? ops.FirstOrDefault(op => string.IsNullOrEmpty(op.aircraftJsonKey));
            if (wanted.Count == 0)
            {
                Log($"hangars: no stock hangar lists the donor; the clone gets no OpAddAircraftToHangars and spawns only where a mission names it" +
                    (existing != null ? $" ({AssetDatabase.GetAssetPath(existing)} left as it is)" : ""));
                return;
            }

            var targets = wanted.Select(kv => new OpAddAircraftToHangars.HangarTarget { hangarUnitJsonKey = kv.Key, hangarNames = kv.Value.ToList() }).ToList();
            var op = existing;
            if (op == null)
            {
                op = ScriptableObject.CreateInstance<OpAddAircraftToHangars>();
                var path = AssetDatabase.GenerateUniqueAssetPath(clone.Folder + "/OpAddAircraftToHangars.asset");
                AssetDatabase.CreateAsset(op, path);
                Changed($"created {path}");
            }

            var same = op.aircraftJsonKey == key && op.hangars != null && op.hangars.Count == targets.Count &&
                       op.hangars.Zip(targets, (a, b) => a.hangarUnitJsonKey == b.hangarUnitJsonKey && a.hangarNames.SequenceEqual(b.hangarNames)).All(x => x);
            if (!same)
            {
                op.aircraftJsonKey = key;
                op.hangars = targets;
                EditorUtility.SetDirty(op);
                Changed($"{AssetDatabase.GetAssetPath(op)} set");
            }
            Log("hangars: " + string.Join(", ", targets.Select(t => t.hangarUnitJsonKey + "[" + string.Join(" ", t.hangarNames) + "]")));
        }

        static void Validate(Donor donor, CloneAssets clone, string key)
        {
            var problems = new List<string>();
            foreach (var path in BlueprinterAssets.GetModAssetPaths(Path.GetFileName(clone.Folder)))
            {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (asset == null || asset is Mesh || asset is Texture || asset is GameObject)
                        continue;
                    var property = new SerializedObject(asset).GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyType == SerializedPropertyType.ObjectReference && IsDonorObject(donor, property.objectReferenceValue))
                            problems.Add($"{Describe(asset)}.{property.propertyPath} still points at the donor's {property.objectReferenceValue.name}");

                        if (property.propertyType == SerializedPropertyType.Generic && property.type.StartsWith("AssetReference", StringComparison.Ordinal))
                        {
                            var guid = property.FindPropertyRelative("m_AssetGUID")?.stringValue;
                            var target = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
                            if (!string.IsNullOrEmpty(guid) && !BlueprinterAssets.IsPathUnder(target, clone.Folder))
                                problems.Add($"{Describe(asset)}.{property.propertyPath} is addressable {guid} ({(string.IsNullOrEmpty(target) ? "not in this project" : target)}); Blueprinter builds only addressables inside the mod");
                        }
                    }
                }
            }

            var definition = new SerializedObject(clone.Definition);
            if (definition.FindProperty("jsonKey").stringValue != key)
                problems.Add($"{AssetDatabase.GetAssetPath(clone.Definition)} jsonKey is not {key}");
            if (definition.FindProperty("unitPrefab").objectReferenceValue != clone.Prefab)
                problems.Add($"{AssetDatabase.GetAssetPath(clone.Definition)} unitPrefab is not the clone's prefab");
            if (definition.FindProperty("aircraftParameters").objectReferenceValue != clone.Parameters)
                problems.Add($"{AssetDatabase.GetAssetPath(clone.Definition)} aircraftParameters is not the clone's parameters");
            var unitDefinitions = clone.Prefab.GetComponentsInChildren<Component>(true)
                .Select(c => c == null ? null : new SerializedObject(c).FindProperty("definition"))
                .Where(p => p != null && p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue != null && p.objectReferenceValue.GetType() == clone.Definition.GetType())
                .Select(p => p.objectReferenceValue).ToList();
            if (unitDefinitions.Count == 0 || unitDefinitions.Any(d => d != clone.Definition))
                problems.Add($"{AssetDatabase.GetAssetPath(clone.Prefab)}: Unit.definition is not the clone's definition");
            if (new SerializedObject(clone.Parameters).FindProperty("liveries").arraySize == 0)
                problems.Add($"{AssetDatabase.GetAssetPath(clone.Parameters)} has no liveries; the aircraft menu indexes that list unchecked");

            Require(problems.Count == 0, $"the clone has {problems.Count} problem(s): " + string.Join(" | ", problems.Take(20)));
            Log("checked: no reference to the donor's prefab, definition or parameters, no addressable outside the mod");
        }

        static IEnumerable<UnityEngine.Object> CloneObjects(CloneAssets clone)
        {
            yield return clone.Definition;
            yield return clone.Parameters;
            foreach (var component in clone.Prefab.GetComponentsInChildren<Component>(true))
            {
                if (component != null)
                    yield return component;
            }
        }

        static bool IsDonorObject(Donor donor, UnityEngine.Object value)
        {
            return value != null && (value == donor.Definition || value == donor.Parameters || AssetDatabase.GetAssetPath(value) == donor.PrefabPath);
        }

        static List<(string key, UnityEngine.Object asset, string path)> FindDefinitions(params string[] roots)
        {
            var found = new List<(string, UnityEngine.Object, string)>();
            foreach (var guid in AssetDatabase.FindAssets(DefinitionTypes, roots.Where(AssetDatabase.IsValidFolder).ToArray()))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (BlueprinterAssets.IsStaleGameAssetPath(path))
                    continue;
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                var key = asset == null ? null : new SerializedObject(asset).FindProperty("jsonKey")?.stringValue;
                if (!string.IsNullOrWhiteSpace(key))
                    found.Add((key, asset, path));
            }
            return found;
        }

        static void Rename(UnityEngine.Object asset, string name)
        {
            if (asset.name == name)
                return;
            asset.name = name;
            EditorUtility.SetDirty(asset);
            prefabChanged |= asset is GameObject;
            Changed($"{AssetDatabase.GetAssetPath(asset)} renamed to {name}");
        }

        static void SetString(SerializedObject so, string path, string value)
        {
            var property = so.FindProperty(path);
            Require(property != null, $"{so.targetObject.GetType().Name} has no field {path}; the game changed");
            SetString(property, value, Describe(so.targetObject) + "." + path);
        }

        static void SetChildString(SerializedProperty parent, string path, string value)
        {
            var property = parent.FindPropertyRelative(path);
            Require(property != null, $"{parent.propertyPath} has no field {path}; the game changed");
            SetString(property, value, parent.propertyPath + "." + path);
        }

        static void SetString(SerializedProperty property, string value, string label)
        {
            if (property.stringValue == value)
                return;
            property.stringValue = value;
            Changed($"{label} = '{value}'");
        }

        static void SetReference(SerializedObject so, string path, UnityEngine.Object value)
        {
            var property = so.FindProperty(path);
            Require(property != null, $"{so.targetObject.GetType().Name} has no field {path}; the game changed");
            SetReference(property, value, Describe(so.targetObject) + "." + path);
        }

        static void SetChildReference(SerializedProperty parent, string path, UnityEngine.Object value)
        {
            var property = parent.FindPropertyRelative(path);
            Require(property != null, $"{parent.propertyPath} has no field {path}; the game changed");
            SetReference(property, value, parent.propertyPath + "." + path);
        }

        static void SetReference(SerializedProperty property, UnityEngine.Object value, string label)
        {
            if (property.objectReferenceValue == value)
                return;
            property.objectReferenceValue = value;
            Changed($"{label} = {(value == null ? "none" : value.name)}");
        }

        static void Apply(SerializedObject so, UnityEngine.Object target)
        {
            if (!so.ApplyModifiedPropertiesWithoutUndo())
                return;
            EditorUtility.SetDirty(target);
            prefabChanged |= target is Component || target is GameObject;
        }

        static void Save(CloneAssets clone)
        {
            if (prefabChanged)
            {
                PrefabUtility.SavePrefabAsset(clone.Prefab, out var saved);
                Require(saved, $"could not save {AssetDatabase.GetAssetPath(clone.Prefab)}");
                prefabChanged = false;
            }
            AssetDatabase.SaveAssets();
        }

        static string Describe(UnityEngine.Object target)
        {
            if (target is Component component)
            {
                var root = component.transform.root;
                var path = AnimationUtility.CalculateTransformPath(component.transform, root);
                return $"{root.name}/{path}:{component.GetType().Name}";
            }
            return target.name;
        }

        static string StripPlaceholder(string name)
        {
            return name.EndsWith(BlueprinterSettings.PlaceholderSuffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - BlueprinterSettings.PlaceholderSuffix.Length)
                : name;
        }

        static void RequireSetup()
        {
            Require(GameAssemblies.IsInstalled && AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Assembly-CSharp"),
                "game assemblies are not imported and compiled; run BlueprinterBatch.ImportGameAssemblies first");
            Require(BlueprinterAssets.GetGameAssetPaths().Length > 0, $"{BlueprinterSettings.GameAssetRootFolder} holds no game assets; run BlueprinterBatch.ImportGameAssets first");
            InitializeGameUniTask();
        }

        // Game OnValidate code run by asset import schedules UniTask work, which throws until UniTask's runtime initializer has
        // run; the game ships UniTask without its editor bootstrap.
        static void InitializeGameUniTask()
        {
            var helper = Type.GetType("Cysharp.Threading.Tasks.PlayerLoopHelper, UniTask");
            Require(helper != null, $"the game's UniTask.dll is not loaded from {GameAssemblies.GeneratedPackagePath}; rerun ImportGameAssemblies");
            var init = helper.GetMethod("Init", BindingFlags.Static | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            Require(init != null, $"the game's UniTask changed: {helper.FullName}.Init() not found");
            init.Invoke(null, null);
        }

        // A missing required argument throws; pass hint null for an optional one.
        static string Arg(string name, string hint)
        {
            var args = Environment.GetCommandLineArgs();
            var at = Array.IndexOf(args, name);
            if (at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("-", StringComparison.Ordinal))
                return args[at + 1];
            if (hint != null)
                throw new ArgumentException($"pass {name} {hint}");
            return null;
        }

        static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static void Changed(string message)
        {
            changes++;
            Log(message);
        }

        static void Log(string message)
        {
            Debug.Log(Tag + message);
        }
    }
}
