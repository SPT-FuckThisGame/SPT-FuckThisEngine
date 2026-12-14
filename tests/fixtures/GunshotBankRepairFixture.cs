// Safe fixture (paused Edit mode, read-only): runs the plugin's own bank repair (BankRegistry/BankRecord) and the burst-tail
// loop length on every weapon sound player in the game's weapon bundles. Bundles are read from the StreamingAssets junction
// only; nothing in the project is saved, imported or deleted. Every bank field is put back before the bundles are unloaded.
EditorApplication.isPaused = true;
var watch = System.Diagnostics.Stopwatch.StartNew();
var all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var report = new System.Text.StringBuilder();
var failures = new System.Collections.Generic.List<string>();
var loaded = new System.Collections.Generic.Dictionary<string, AssetBundle>();
var created = new System.Collections.Generic.List<UnityEngine.Object>();
object registry = null;
System.Type registryType = null;
var root = System.IO.Path.GetDirectoryName(Application.dataPath).Replace((char)92, (char)47) + "/StreamingAssets/Windows/";

System.Func<object, string, object> Field = (o, n) => o.GetType().GetField(n, all).GetValue(o);
System.Func<object, string, object> Prop = (o, n) => o.GetType().GetProperty(n, all).GetValue(o, null);
System.Func<AudioClip, string, bool> Named = (c, m) => c != null && c.name.IndexOf(m, System.StringComparison.OrdinalIgnoreCase) >= 0;
System.Func<EFT.DistanceVarity, string, bool> GroupNamed = (g, m) =>
{
    if (g == null || g.Clips == null) return false;
    foreach (var c in g.Clips) if (c != null && c.name.IndexOf(m, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
    return false;
};
System.Func<EFT.DistanceVarity, bool> GroupHasClips = g =>
{
    if (g == null || g.Clips == null) return false;
    foreach (var c in g.Clips) if (c != null) return true;
    return false;
};
System.Func<EFT.SoundBank, int> EnvCount = b => b.Environments == null ? 0 : (b.HasEnvironment ? b.Environments.Length : System.Math.Min(1, b.Environments.Length));
System.Func<EFT.DistanceVarity, string> Names = g =>
{
    var list = new System.Collections.Generic.List<string>();
    if (g != null && g.Clips != null) foreach (var c in g.Clips) list.Add(c != null ? c.name : "null");
    return string.Join(", ", list.ToArray());
};

try
{
    System.Reflection.Assembly.LoadFrom("@@SPT@@/BepInEx/core/BepInEx.dll");
    System.Reflection.Assembly.LoadFrom("@@SPT@@/BepInEx/core/0Harmony.dll");
    var plugin = System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes("@@BIN@@/FuckThisEngine.dll"));
    registryType = plugin.GetType("FuckThisEngine.Gunshots.BankRegistry", true);
    var optionsType = plugin.GetType("FuckThisEngine.Gunshots.BankRepairOptions", true);
    var recordType = plugin.GetType("FuckThisEngine.Gunshots.BankRecord", true);
    var loopLength = plugin.GetType("FuckThisEngine.Gunshots.BurstTailAlignment", true).GetMethod("LoopLength", all);
    var options = System.Activator.CreateInstance(optionsType, all, null, new object[] { true, true, true }, null);
    registry = System.Activator.CreateInstance(registryType, all, null, new object[0], null);
    var register = registryType.GetMethod("Register", all);
    var clear = registryType.GetMethod("Clear", all);
    var records = registryType.GetProperty("Records", all);
    var apply = recordType.GetMethod("Apply", all);

    // ---- manifest: weapon containers that depend on an audio bank bundle
    var manifestText = System.IO.File.ReadAllText(root + "Windows.json");
    var deps = new System.Collections.Generic.Dictionary<string, string[]>();
    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(manifestText, "\"([^\"]+)\":\\{\"FileName\":\"[^\"]*\",\"Crc\":\\d+,\"Hash\":\\{[^}]*\\},\"Dependencies\":\\[([^\\]]*)\\]\\}"))
    {
        var list = new System.Collections.Generic.List<string>();
        foreach (System.Text.RegularExpressions.Match d in System.Text.RegularExpressions.Regex.Matches(m.Groups[2].Value, "\"([^\"]+)\"")) list.Add(d.Groups[1].Value);
        deps[m.Groups[1].Value] = list.ToArray();
    }

    var containers = new System.Collections.Generic.List<string>();
    foreach (var pair in deps)
    {
        if (!pair.Key.EndsWith("_container.bundle") || !pair.Key.Contains("/weapons/")) continue;
        foreach (var d in pair.Value) if (d.StartsWith("assets/content/audio/banks/")) { containers.Add(pair.Key); break; }
    }

    containers.Sort(System.StringComparer.Ordinal);
    report.AppendLine("manifest entries " + deps.Count + ", weapon containers with audio banks " + containers.Count);

    // ---- load weapon by weapon, snapshot, register (the plugin's own code repairs on registration)
    var snapRolloff = new System.Collections.Generic.Dictionary<int, float>();
    var snapGroups = new System.Collections.Generic.Dictionary<int, EFT.DistanceVarity[][]>();
    var bankById = new System.Collections.Generic.Dictionary<int, EFT.SoundBank>();
    var weaponsOf = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<string>>();
    var autoBanks = new System.Collections.Generic.Dictionary<int, EFT.SoundBank>();
    var players = 0;
    var containersWithoutPlayer = new System.Collections.Generic.List<string>();
    foreach (var container in containers)
    {
        var stack = new System.Collections.Generic.Stack<string>();
        var closure = new System.Collections.Generic.List<string>();
        stack.Push(container);
        while (stack.Count > 0)
        {
            var key = stack.Pop();
            if (closure.Contains(key)) continue;
            closure.Add(key);
            foreach (var d in deps[key]) if (d.StartsWith("assets/content/audio/")) stack.Push(d);
        }

        foreach (var key in closure)
        {
            if (key == container || loaded.ContainsKey(key)) continue;
            var dependency = AssetBundle.LoadFromFile(root + key);
            if (dependency == null) { failures.Add("cannot load dependency bundle " + key); continue; }
            loaded[key] = dependency;
        }

        var bundle = AssetBundle.LoadFromFile(root + container);
        if (bundle == null) { failures.Add("cannot load container " + container); continue; }
        // Kept until the end: a few weapons embed their SoundBank assets in the container, and Unload(true) would destroy them.
        loaded[container] = bundle;
        {
            var found = 0;
            foreach (var go in bundle.LoadAllAssets<GameObject>())
            {
                foreach (var p in go.GetComponentsInChildren<WeaponSoundPlayer>(true))
                {
                    found++;
                    players++;
                    var slots = new EFT.SoundBank[] { p.Body, p.Tail, p.Doublet, p.BodySilenced, p.TailSilenced, p.DoubletSilenced };
                    foreach (var bank in slots)
                    {
                        if (bank == null) continue;
                        var id = bank.GetInstanceID();
                        if (!snapRolloff.ContainsKey(id))
                        {
                            snapRolloff[id] = bank.Rolloff;
                            bankById[id] = bank;
                            var envs = new EFT.DistanceVarity[bank.Environments == null ? 0 : bank.Environments.Length][];
                            for (var e = 0; e < envs.Length; e++) envs[e] = (EFT.DistanceVarity[])bank.Environments[e].Clips.Clone();
                            snapGroups[id] = envs;
                            weaponsOf[id] = new System.Collections.Generic.List<string>();
                        }

                        if (!weaponsOf[id].Contains(go.name)) weaponsOf[id].Add(go.name);
                    }

                    if (p.IsAutoWeapon)
                    {
                        if (p.Body != null) autoBanks[p.Body.GetInstanceID()] = p.Body;
                        if (p.BodySilenced != null) autoBanks[p.BodySilenced.GetInstanceID()] = p.BodySilenced;
                    }

                    register.Invoke(registry, new object[] { p, true, options });
                }
            }

            if (found == 0) containersWithoutPlayer.Add(container);
        }
    }

    report.AppendLine("weapon sound players " + players + ", banks " + bankById.Count + ", auto-weapon body banks " + autoBanks.Count + ", containers without a player " + containersWithoutPlayer.Count);

    // ---- collect record data while the repair is applied
    var silencedOnly = new System.Collections.Generic.HashSet<int>();
    var unsilencedOnly = new System.Collections.Generic.HashSet<int>();
    var shared = new System.Collections.Generic.HashSet<int>();
    var byRuleCount = new System.Collections.Generic.SortedDictionary<string, int>();
    var byRuleBanks = new System.Collections.Generic.SortedDictionary<string, System.Collections.Generic.SortedDictionary<string, int>>();
    var changeLines = new System.Collections.Generic.List<string>();
    var changeCountBefore = 0;
    foreach (var record in (System.Collections.IEnumerable)records.GetValue(registry, null))
    {
        var bank = (EFT.SoundBank)Prop(record, "Bank");
        var id = bank.GetInstanceID();
        var inUn = (bool)Prop(record, "InUnsilencedSlot");
        var inSil = (bool)Prop(record, "InSilencedSlot");
        if (inSil && inUn) shared.Add(id); else if (inSil) silencedOnly.Add(id); else unsilencedOnly.Add(id);
        foreach (var change in (System.Collections.IEnumerable)Prop(record, "Changes"))
        {
            changeCountBefore++;
            var rule = Field(change, "Rule").ToString();
            byRuleCount[rule] = (byRuleCount.ContainsKey(rule) ? byRuleCount[rule] : 0) + 1;
            if (!byRuleBanks.ContainsKey(rule)) byRuleBanks[rule] = new System.Collections.Generic.SortedDictionary<string, int>();
            byRuleBanks[rule][bank.name] = (byRuleBanks[rule].ContainsKey(bank.name) ? byRuleBanks[rule][bank.name] : 0) + 1;
            var line = rule + " " + bank.name + " ";
            if ((bool)Prop(change, "IsGroup"))
            {
                var env = (int)Field(change, "Environment");
                var group = (int)Field(change, "Group");
                line += "env" + env + " g" + group + ": [" + Names((EFT.DistanceVarity)Field(change, "OriginalGroup")) + "] -> [" + Names(bank.Environments[env].Clips[group]) + "]";
            }
            else
            {
                line += "rolloff " + (float)Field(change, "OriginalRolloff") + " -> " + bank.Rolloff;
            }

            changeLines.Add(line + "  (weapons: " + string.Join(", ", weaponsOf[id].GetRange(0, System.Math.Min(3, weaponsOf[id].Count)).ToArray()) + ")");
        }
    }

    // ---- scans over every registered bank (state as currently set)
    System.Func<int, string> WeaponText = id => string.Join(", ", weaponsOf[id].GetRange(0, System.Math.Min(3, weaponsOf[id].Count)).ToArray());
    System.Func<System.Collections.Generic.List<string>[]> Scan = () =>
    {
        var empty = new System.Collections.Generic.List<string>();
        var silencedInUnsilenced = new System.Collections.Generic.List<string>();
        var mixups = new System.Collections.Generic.List<string>();
        var unfixable = new System.Collections.Generic.List<string>();
        var rolloff = new System.Collections.Generic.List<string>();
        foreach (var pair in bankById)
        {
            var bank = pair.Value;
            var id = pair.Key;
            if (silencedOnly.Contains(id) && (bank.Rolloff < 100f || bank.Rolloff > 300f)) rolloff.Add(bank.name + " rolloff " + bank.Rolloff);
            if (unsilencedOnly.Contains(id))
            {
                for (var e = 0; e < EnvCount(bank); e++)
                {
                    var groups = bank.Environments[e].Clips;
                    var anyClean = false;
                    for (var g = 0; groups != null && g < groups.Length; g++)
                        if (GroupHasClips(groups[g]) && !GroupNamed(groups[g], "silenced")) anyClean = true;

                    for (var g = 0; groups != null && g < groups.Length; g++)
                    {
                        if (!GroupNamed(groups[g], "silenced")) continue;
                        var line = bank.name + " env" + e + " g" + g + " [" + Names(groups[g]) + "]";
                        // A bank whose clips in this environment are all silenced has nothing to replace them with.
                        if (anyClean) silencedInUnsilenced.Add(line); else unfixable.Add(line + " (every clip of the environment is a silenced one; weapons: " + WeaponText(id) + ")");
                    }
                }
            }

            if (bank.BlendOptions == null || bank.Environments == null) continue;
            for (var e = 0; e < EnvCount(bank); e++)
            {
                if (bank.Environments[e].Clips == null || bank.Environments[e].Clips.Length < 3) continue;
                for (var g = 0; g < 3; g++)
                    if (!GroupHasClips(bank.Environments[e].Clips[g])) empty.Add(bank.name + " env" + e + " g" + g + (silencedOnly.Contains(id) ? " (silenced)" : ""));

                if (!bank.HasEnvironment || e > 1) continue;
                var wrong = e == 0 ? "indoor" : "outdoor";
                var anyRight = false;
                for (var g = 0; g < 3; g++)
                {
                    var group = bank.Environments[e].Clips[g];
                    if (GroupHasClips(group) && !GroupNamed(group, wrong)) anyRight = true;
                }

                for (var g = 0; g < 3; g++)
                {
                    if (!GroupNamed(bank.Environments[e].Clips[g], wrong)) continue;
                    var line = bank.name + " env" + e + " g" + g + " [" + Names(bank.Environments[e].Clips[g]) + "]";
                    if (anyRight) mixups.Add(line); else unfixable.Add(line + " (weapons: " + WeaponText(id) + ")");
                }
            }
        }

        return new[] { empty, silencedInUnsilenced, mixups, unfixable, rolloff };
    };

    var after = Scan();
    report.AppendLine();
    report.AppendLine("== repaired state: empty groups " + after[0].Count + ", silenced clips in unsilenced banks " + after[1].Count + ", indoor/outdoor mix-ups " + after[2].Count + " (left alone, no right clip: " + after[3].Count + "), silenced-only rolloff out of [100,300] " + after[4].Count);
    foreach (var l in after[0]) { report.AppendLine("  EMPTY " + l); failures.Add("empty group left: " + l); }
    foreach (var l in after[1]) { report.AppendLine("  SILENCED-IN-UNSILENCED " + l); failures.Add("silenced clip in unsilenced bank: " + l); }
    foreach (var l in after[2]) { report.AppendLine("  MIXUP " + l); failures.Add("slot mix-up left: " + l); }
    foreach (var l in after[3]) report.AppendLine("  no right clip, unchanged: " + l);
    foreach (var l in after[4]) { report.AppendLine("  ROLLOFF " + l); failures.Add("silenced rolloff out of range: " + l); }

    // ---- idempotency: applying again must change nothing
    var changeCountAgain = 0;
    foreach (var record in (System.Collections.IEnumerable)records.GetValue(registry, null))
    {
        apply.Invoke(record, new object[] { options });
        foreach (var change in (System.Collections.IEnumerable)Prop(record, "Changes")) changeCountAgain++;
    }

    report.AppendLine("== idempotency: changes " + changeCountBefore + " -> " + changeCountAgain + " after a second Apply");
    if (changeCountAgain != changeCountBefore) failures.Add("a second Apply changed " + (changeCountAgain - changeCountBefore) + " more entries");

    // ---- changes per rule
    report.AppendLine();
    report.AppendLine("== changes per rule (total " + changeCountBefore + ")");
    foreach (var pair in byRuleCount)
    {
        var parts = new System.Collections.Generic.List<string>();
        foreach (var bankPair in byRuleBanks[pair.Key]) parts.Add(bankPair.Key + (bankPair.Value > 1 ? " x" + bankPair.Value : ""));
        report.AppendLine(pair.Key + ": " + pair.Value + " changes in " + byRuleBanks[pair.Key].Count + " banks: " + string.Join(", ", parts.ToArray()));
    }

    report.AppendLine();
    report.AppendLine("== every change");
    changeLines.Sort(System.StringComparer.Ordinal);
    foreach (var l in changeLines) report.AppendLine(l);
    if (shared.Count > 0)
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (var id in shared) names.Add(bankById[id].name);
        names.Sort(System.StringComparer.Ordinal);
        report.AppendLine("banks in both slot kinds (classified unsilenced, silenced-only rules skipped): " + string.Join(", ", names.ToArray()));
    }

    // ---- loop length: the plugin's function against the clip that really loops, on real picks of every auto body bank
    var distances = new float[] { 1f, 10f, 29.9f, 40f, 54.9f, 70f, 99.9f, 150f, 500f };
    var picks = 0;
    var loopBad = 0;
    var emptyPicks = 0;
    var vanillaOff = 0;
    var blendPairsDiffering = 0;
    var blendPairs = 0;
    var clipChecks = 0;
    var mismatchBanks = new System.Collections.Generic.List<string>();
    foreach (var pair in autoBanks)
    {
        var bank = pair.Value;
        var maxError = 0f;
        for (var e = 0; e < EnvCount(bank); e++)
        {
            for (var g = 0; g < 3 && bank.Environments[e].Clips != null && g < bank.Environments[e].Clips.Length; g++)
            {
                foreach (var c in bank.Environments[e].Clips[g].Clips)
                {
                    if (c == null) continue;
                    clipChecks++;
                    maxError = System.Math.Max(maxError, System.Math.Abs(bank.ClipLength - c.length));
                    var single = (float)loopLength.Invoke(null, new object[] { c, null, 1f });
                    if (System.Math.Abs(single - c.length) > 0.005f) { loopBad++; failures.Add("LoopLength(single clip) " + bank.name + " " + c.name + ": " + single + " vs " + c.length); }
                }
            }

            foreach (var d in distances)
            {
                for (var k = 0; k < 10; k++)
                {
                    AudioClip c1 = null, c2 = null;
                    var proportions = 0f;
                    bank.PickClipsByDistance(ref c1, ref c2, ref proportions, e, d);
                    picks++;
                    var w1 = c1 != null ? proportions : 0f;
                    var w2 = c2 != null ? 1f - proportions : 0f;
                    var dominant = w1 >= w2 ? c1 : c2;
                    if (dominant == null) { emptyPicks++; continue; }
                    if (c1 != null && c2 != null) { blendPairs++; if (System.Math.Abs(c1.length - c2.length) > 0.02f) blendPairsDiffering++; }
                    var length = (float)loopLength.Invoke(null, new object[] { c1, c2, proportions });
                    if (System.Math.Abs(length - dominant.length) > 0.005f) { loopBad++; if (loopBad < 20) failures.Add("LoopLength " + bank.name + " env" + e + " d" + d + ": " + length + " vs " + dominant.length); }
                    if (System.Math.Abs(bank.ClipLength - dominant.length) > 0.02f) vanillaOff++;
                }
            }
        }

        if (maxError > 0.02f)
        {
            mismatchBanks.Add(bank.name + " stored " + bank.ClipLength.ToString("0.000") + " s, worst clip off by " + (maxError * 1000f).ToString("0") + " ms (" + string.Join(", ", weaponsOf[pair.Key].GetRange(0, System.Math.Min(3, weaponsOf[pair.Key].Count)).ToArray()) + ")");
        }
    }

    report.AppendLine();
    report.AppendLine("== loop length: " + clipChecks + " clip checks and " + picks + " picks over " + autoBanks.Count + " auto body banks; wrong " + loopBad + ", empty picks " + emptyPicks);
    report.AppendLine("vanilla stored length differs from the dominant clip by over 20 ms in " + vanillaOff + " of " + (picks - emptyPicks) + " picks; blend pairs " + blendPairs + ", of which the two loops differ by over 20 ms: " + blendPairsDiffering);
    mismatchBanks.Sort(System.StringComparer.Ordinal);
    report.AppendLine("auto banks whose stored length is off by over 20 ms from a clip: " + mismatchBanks.Count);
    foreach (var l in mismatchBanks) report.AppendLine("  " + l);

    // ---- synthetic bank: the branches no shipped bank reaches (a group mixing rooms, nearest-group fallback, rolloff clamp)
    var synthetic = new System.Collections.Generic.List<string>();
    System.Func<string, AudioClip> Clip = n => { var c = AudioClip.Create(n, 100, 1, 44100, false); c.name = n; created.Add(c); return c; };
    System.Func<string[], EFT.DistanceVarity> Group = ns => { var g = new EFT.DistanceVarity(); g.Clips = new AudioClip[ns.Length]; for (var i = 0; i < ns.Length; i++) g.Clips[i] = Clip(ns[i]); return g; };
    var synth = ScriptableObject.CreateInstance<EFT.SoundBank>();
    created.Add(synth);
    synth.name = "synthetic";
    synth.HasEnvironment = true;
    var blendField = typeof(EFT.SoundBank).GetField("BlendOptions");
    synth.GetType().GetField("BlendOptions").SetValue(synth, typeof(ScriptableObject).IsAssignableFrom(blendField.FieldType) ? (object)ScriptableObject.CreateInstance(blendField.FieldType) : System.Activator.CreateInstance(blendField.FieldType));
    if (synth.BlendOptions is UnityEngine.Object blendObject) created.Add(blendObject);
    synth.Rolloff = 600f;
    var synthOutdoor = new EFT.EnvironmentVariety();
    synthOutdoor.Clips = new EFT.DistanceVarity[] { Group(new[] { "s_outdoor_a" }), Group(new[] { "s_outdoor_b", "s_indoor_c" }), Group(new[] { "s_indoor_d" }) };
    var synthIndoor = new EFT.EnvironmentVariety();
    synthIndoor.Clips = new EFT.DistanceVarity[] { Group(new[] { "s_indoor_x" }), Group(new[] { "s_outdoor_y" }), Group(new string[0]) };
    synth.Environments = new EFT.EnvironmentVariety[] { synthOutdoor, synthIndoor };
    var originalOutdoor1 = synthOutdoor.Clips[1];
    var originalOutdoor2 = synthOutdoor.Clips[2];
    var originalIndoor1 = synthIndoor.Clips[1];
    var synthRecord = recordType.GetConstructors(all)[0].Invoke(new object[] { synth });
    recordType.GetMethod("Note", all).Invoke(synthRecord, new object[] { true, null });
    apply.Invoke(synthRecord, new object[] { options });
    System.Action<bool, string> Check = (ok, what) => { synthetic.Add((ok ? "ok   " : "FAIL ") + what); if (!ok) failures.Add("synthetic: " + what); };
    Check(synth.Rolloff == 130f, "silenced-only rolloff 600 -> 130 (is " + synth.Rolloff + ")");
    Check(Names(synthOutdoor.Clips[1]) == "s_outdoor_b", "mixed outdoor group keeps its outdoor clip only (is [" + Names(synthOutdoor.Clips[1]) + "])");
    Check(synthOutdoor.Clips[2] == synthOutdoor.Clips[1], "all-indoor outdoor far group takes the nearest right group, the repaired mid group");
    Check(Names(synthIndoor.Clips[1]) == "s_indoor_x" && synthIndoor.Clips[1] == synthIndoor.Clips[0], "outdoor clip in the indoor mid group: the close group replaces it");
    Check(synthIndoor.Clips[2] == synthIndoor.Clips[1], "empty indoor far group filled from the repaired mid group (suppressed far bands on)");
    var syntheticChanges = 0;
    foreach (var change in (System.Collections.IEnumerable)Prop(synthRecord, "Changes")) syntheticChanges++;
    apply.Invoke(synthRecord, new object[] { options });
    var syntheticChangesAgain = 0;
    foreach (var change in (System.Collections.IEnumerable)Prop(synthRecord, "Changes")) syntheticChangesAgain++;
    Check(syntheticChanges == syntheticChangesAgain, "a second Apply adds no journal entries (" + syntheticChanges + " entries)");
    recordType.GetMethod("Restore", all).Invoke(synthRecord, null);
    Check(synth.Rolloff == 600f && synthOutdoor.Clips[1] == originalOutdoor1 && synthOutdoor.Clips[2] == originalOutdoor2 && synthIndoor.Clips[1] == originalIndoor1, "Restore puts the rolloff and every group back");
    report.AppendLine();
    report.AppendLine("== synthetic bank");
    foreach (var l in synthetic) report.AppendLine("  " + l);

    // ---- restore: the game's data is back exactly
    clear.Invoke(registry, null);
    registry = null;
    var restoreBad = 0;
    foreach (var pair in bankById)
    {
        var bank = pair.Value;
        if (bank.Rolloff != snapRolloff[pair.Key]) { restoreBad++; failures.Add("restore: rolloff of " + bank.name); }
        var snap = snapGroups[pair.Key];
        for (var e = 0; e < snap.Length; e++)
            for (var g = 0; g < snap[e].Length; g++)
                if (!ReferenceEquals(bank.Environments[e].Clips[g], snap[e][g])) { restoreBad++; failures.Add("restore: " + bank.name + " env" + e + " g" + g); }
    }

    report.AppendLine();
    report.AppendLine("== restore: " + restoreBad + " banks/groups differ from the snapshot after Clear");

    // ---- the vanilla state, for the numbers
    var before = Scan();
    report.AppendLine("== vanilla state: empty groups " + before[0].Count + " (silenced " + before[0].FindAll(s => s.EndsWith("(silenced)")).Count + "), silenced clips in unsilenced banks " + before[1].Count + ", mix-ups " + before[2].Count + " (+" + before[3].Count + " with no right clip), silenced-only rolloff out of [100,300] " + before[4].Count);
    foreach (var l in before[4]) report.AppendLine("  vanilla ROLLOFF " + l);
    foreach (var l in before[2]) report.AppendLine("  vanilla MIXUP " + l);
    foreach (var l in before[1]) report.AppendLine("  vanilla SILENCED-IN-UNSILENCED " + l);
}
catch (System.Exception ex)
{
    failures.Add("exception: " + ex);
}
finally
{
    if (registry != null) registryType.GetMethod("Clear", all).Invoke(registry, null);
    foreach (var b in loaded.Values) b.Unload(true);
    foreach (var o in created) if (o != null) UnityEngine.Object.DestroyImmediate(o);
}

report.AppendLine();
report.AppendLine("elapsed " + watch.Elapsed.TotalSeconds.ToString("0.0") + " s, unity allocated " + (UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576) + " MB before unload, bundles loaded " + loaded.Count);
if (failures.Count == 0)
{
    report.AppendLine("GUNSHOT_BANK_REPAIR_PASS");
}
else
{
    report.AppendLine("GUNSHOT_BANK_REPAIR_FAIL: " + failures.Count + " failure(s)");
    for (var i = 0; i < System.Math.Min(failures.Count, 40); i++) report.AppendLine("  " + failures[i]);
}

System.IO.File.WriteAllText("@@OUT@@/gunshot-bank-repair.txt", report.ToString());
return report.ToString();
