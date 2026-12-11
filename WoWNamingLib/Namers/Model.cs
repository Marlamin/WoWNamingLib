using DBCD;
using WoWNamingLib.Services;

namespace WoWNamingLib.Namers
{
    public static class Model
    {
        public struct SpellEntry
        {
            public uint SpellID;
            public string SpellName;
            public uint EventStart;
        }

        public static Dictionary<uint, List<SpellEntry>> spellNames = [];
        public static Dictionary<uint, string> spellNamesClean = [];
        private static HashSet<uint> spellFDIDs = [];
        private static uint fileDataID;
        private static string currentModelName = "";
        private static bool spellsLoaded = false;
        private static Lock spellLock = new Lock();

        private static string GetCFDSuffixedName(DBCDRow cfdRow, Dictionary<uint, string> racePrefix, string modelName)
        {
            if (!racePrefix.TryGetValue(uint.Parse(cfdRow["RaceID"].ToString()!), out string? miniComponentRace))
            {
                Console.WriteLine("!!! Unknown race prefix for race ID " + cfdRow["RaceID"].ToString());
                miniComponentRace = "xx";
            }

            var miniComponentGender = uint.Parse(cfdRow["GenderIndex"].ToString()!) switch
            {
                0 => "m",
                1 => "f",
                2 or 3 => "u",
                _ => throw new Exception("unknown component gender index " + cfdRow["GenderIndex"].ToString()),
            };

            if (cfdRow["PositionIndex"].ToString() == "-1")
            {
                return modelName + "_" + miniComponentRace + "_" + miniComponentGender;
            }
            else if (cfdRow["PositionIndex"].ToString() == "0")
            {
                return modelName + "_l";
            }
            else if (cfdRow["PositionIndex"].ToString() == "1")
            {
                return modelName + "_r";
            }
            else
            {
                return "";
            }
        }
        public static void LoadSpellMap()
        {
            spellLock.Enter();

            if (spellsLoaded)
            {
                spellLock.Exit();
                return;
            }

            var svenMap = new Dictionary<uint, uint>();

            var svkmaDB = Namer.LoadDBC("SpellVisualKitModelAttach");
            if (!svkmaDB.AvailableColumns.Contains("SpellVisualEffectNameID") || !svkmaDB.AvailableColumns.Contains("ParentSpellVisualKitID") || !svkmaDB.AvailableColumns.Contains("LowDefModelAttachID"))
                throw new Exception("SpellVisualKitModelAttach DB2 does not contain SpellVisualEffectNameID, ParentSpellVisualKitID or LowDefModelAttachID columns");

            var svkeDB = Namer.LoadDBC("SpellVisualKitEffect");
            if (!svkeDB.AvailableColumns.Contains("EffectType") || !svkeDB.AvailableColumns.Contains("Effect") || !svkeDB.AvailableColumns.Contains("ParentSpellVisualKitID"))
                throw new Exception("SpellVisualKitEffect DB2 does not contain EffectType, Effect or ParentSpellVisualKitID columns");

            var sveDB = Namer.LoadDBC("SpellVisualEvent");
            if (!sveDB.AvailableColumns.Contains("SpellVisualKitID") || !sveDB.AvailableColumns.Contains("SpellVisualID") || !sveDB.AvailableColumns.Contains("StartEvent"))
                throw new Exception("SpellVisualEvent DB2 does not contain SpellVisualKitID, SpellVisualID or StartEvent columns");

            var svToSpellDB = Namer.LoadDBC("SpellXSpellVisual");
            if (!svToSpellDB.AvailableColumns.Contains("SpellVisualID") || !svToSpellDB.AvailableColumns.Contains("SpellID"))
                throw new Exception("SpellXSpellVisual DB2 does not contain SpellVisualID or SpellID columns");

            var spellVisualDB = Namer.LoadDBC("SpellVisual");
            if (!spellVisualDB.AvailableColumns.Contains("SpellVisualMissileSetID") || !spellVisualDB.AvailableColumns.Contains("HostileSpellVisualID") || !spellVisualDB.AvailableColumns.Contains("CasterSpellVisualID") || !spellVisualDB.AvailableColumns.Contains("LowViolenceSpellVisualID") || !spellVisualDB.AvailableColumns.Contains("ReducedUnexpectedCameraMovementSpellVisualID"))
                throw new Exception("SpellVisual DB2 does not contain SpellVisualID, SpellVisualMissileSetID, HostileSpellVisualID, CasterSpellVisualID, LowViolenceSpellVisualID or ReducedUnexpectedCameraMovementSpellVisualID columns");

            var svenToKit = new Dictionary<uint, List<uint>>();
            var svkmaIDToSvenID = new Dictionary<int, uint>();

            foreach (var svkmaEntry in svkmaDB.Values)
            {
                var svenID = uint.Parse(svkmaEntry["SpellVisualEffectNameID"].ToString()!);
                var svkID = uint.Parse(svkmaEntry["ParentSpellVisualKitID"].ToString()!);

                svkmaIDToSvenID.Add(svkmaEntry.ID, svenID);

                if (!svenToKit.TryGetValue(svenID, out List<uint>? kitIDs))
                {
                    svenToKit.Add(svenID, [svkID]);
                }
                else
                {
                    if (!kitIDs.Contains(svkID))
                        kitIDs.Add(svkID);
                }

                var lowDefModelAttachID = uint.Parse(svkmaEntry["LowDefModelAttachID"].ToString()!);
                if (lowDefModelAttachID != 0)
                {
                    if (svkmaDB.TryGetValue((int)lowDefModelAttachID, out var lowDefEntry))
                    {
                        // ParentSpellVisualKitID is the same as the parent, so we can just use that
                        var lowDefSvenID = uint.Parse(lowDefEntry["SpellVisualEffectNameID"].ToString()!);
                        if (!svenToKit.TryGetValue(lowDefSvenID, out List<uint>? lowDefKitIDs))
                        {
                            svenToKit.Add(lowDefSvenID, [svkID]);
                        }
                        else
                        {
                            if (!lowDefKitIDs.Contains(svkID))
                                lowDefKitIDs.Add(svkID);
                        }
                    }
                }
            }

            foreach (var svkeEntry in svkeDB.Values)
            {
                if (uint.Parse(svkeEntry["EffectType"].ToString()!) != 2)
                    continue;

                var spkmaID = uint.Parse(svkeEntry["Effect"].ToString()!);
                var svkID = uint.Parse(svkeEntry["ParentSpellVisualKitID"].ToString()!);

                if (svkmaIDToSvenID.TryGetValue((int)spkmaID, out var svenID))
                {
                    if (!svenToKit.TryGetValue(svenID, out var kitIDs))
                    {
                        svenToKit.Add(svenID, [svkID]);
                    }
                    else
                    {
                        if (!kitIDs.Contains(svkID))
                            kitIDs.Add(svkID);
                    }
                }
            }

            var svkToType = new Dictionary<uint, uint>();
            var kitToVisual = new Dictionary<uint, List<uint>>();
            var spellMissileToSpell = new Dictionary<uint, List<uint>>();

            foreach (var sveEntry in sveDB.Values)
            {
                var svkID = uint.Parse(sveEntry["SpellVisualKitID"].ToString()!);
                var svID = uint.Parse(sveEntry["SpellVisualID"].ToString()!);

                if (!svkToType.ContainsKey(svkID))
                    svkToType.Add(svkID, uint.Parse(sveEntry["StartEvent"].ToString()!));

                if (svID == 0)
                    continue;

                if (!kitToVisual.TryGetValue(svkID, out var svIDs))
                    kitToVisual.Add(svkID, [svID]);
                else
                    svIDs.Add(svID);
            }

            var spellVisualToSpell = new Dictionary<uint, List<(uint spellID, string context)>>();
            foreach (var svToSpellEntry in svToSpellDB.Values)
            {
                var svID = uint.Parse(svToSpellEntry["SpellVisualID"].ToString()!);
                var spellID = uint.Parse(svToSpellEntry["SpellID"].ToString()!);

                if (!spellVisualToSpell.TryGetValue(svID, out List<(uint, string)>? spellIDs))
                    spellVisualToSpell.Add(svID, [(spellID, "main")]);
                else
                    spellIDs.Add((spellID, "main"));

                // Also add alternative visuals to the same spell
                if (spellVisualDB.TryGetValue((int)svID, out var svRecord))
                {
                    if (spellVisualDB.AvailableColumns.Contains("SpellVisualMissileSetID"))
                    {
                        var spellMissileSetID = uint.Parse(svRecord["SpellVisualMissileSetID"].ToString()!);
                        if (!spellMissileToSpell.TryGetValue(spellMissileSetID, out List<uint>? missileSpellIDs))
                            spellMissileToSpell.Add(spellMissileSetID, [spellID]);
                        else
                            missileSpellIDs.Add(spellID);
                    }

                    if (spellVisualDB.AvailableColumns.Contains("HostileSpellVisualID"))
                    {
                        var hostileSVID = uint.Parse(svRecord["HostileSpellVisualID"].ToString()!);
                        if (hostileSVID != 0)
                        {
                            if (!spellVisualToSpell.TryGetValue(hostileSVID, out List<(uint, string)>? hostileSpellIDs))
                                spellVisualToSpell.Add(hostileSVID, [(spellID, "Hostile")]);
                            else
                                hostileSpellIDs.Add((spellID, "Hostile"));
                        }
                    }

                    if (spellVisualDB.AvailableColumns.Contains("CasterSpellVisualID"))
                    {
                        var casterSVID = uint.Parse(svRecord["CasterSpellVisualID"].ToString()!);
                        if (casterSVID != 0)
                        {
                            if (!spellVisualToSpell.TryGetValue(casterSVID, out List<(uint, string)>? casterSpellIDs))
                                spellVisualToSpell.Add(casterSVID, [(spellID, "Caster")]);
                            else
                                casterSpellIDs.Add((spellID, "Caster"));
                        }
                    }

                    if (spellVisualDB.AvailableColumns.Contains("LowViolenceSpellVisualID"))
                    {
                        var lvSVID = uint.Parse(svRecord["LowViolenceSpellVisualID"].ToString()!);
                        if (lvSVID != 0)
                        {
                            if (!spellVisualToSpell.TryGetValue(lvSVID, out List<(uint, string)>? lvSpellIDs))
                                spellVisualToSpell.Add(lvSVID, [(spellID, "LowViolence")]);
                            else
                                lvSpellIDs.Add((spellID, "LowViolence"));
                        }
                    }

                    if (spellVisualDB.AvailableColumns.Contains("ReducedUnexpectedCameraMovementSpellVisualID"))
                    {
                        var redSVID = uint.Parse(svRecord["ReducedUnexpectedCameraMovementSpellVisualID"].ToString()!);
                        if (redSVID != 0)
                        {
                            if (!spellVisualToSpell.TryGetValue(redSVID, out List<(uint, string)>? redSpellIDs))
                                spellVisualToSpell.Add(redSVID, [(spellID, "ReducedMovement")]);
                            else
                                redSpellIDs.Add((spellID, "ReducedMovement"));
                        }
                    }
                }
            }

            IDBCDStorage spellNameDB;

            if (!CASCManager.FileExists(1990283))
                spellNameDB = Namer.LoadDBC("Spell");
            else
                spellNameDB = Namer.LoadDBC("SpellName");

            if (!spellNameDB.AvailableColumns.Contains("ID") || !spellNameDB.AvailableColumns.Contains("Name_lang"))
                throw new Exception("SpellName/Spell DB2 does not contain ID or Name_lang columns");

            var spellToSpellName = new Dictionary<uint, string>();
            foreach (var spellNameEntry in spellNameDB.Values)
            {
                var spellID = uint.Parse(spellNameEntry["ID"].ToString()!);
                var spellName = spellNameEntry["Name_lang"].ToString()!;
                spellToSpellName.Add(spellID, spellName);
            }

            var svenDB = Namer.LoadDBC("SpellVisualEffectName");
            if (!svenDB.AvailableColumns.Contains("ModelFileDataID") || !svenDB.AvailableColumns.Contains("Type"))
                throw new Exception("SpellVisualEffectName DB2 does not contain ModelFileDataID or Type columns");

            foreach (var svenEntry in svenDB.Values)
            {
                var svenFDID = uint.Parse(svenEntry["ModelFileDataID"].ToString()!);
                if (svenFDID == 0)
                    continue;

                if (uint.Parse(svenEntry["Type"].ToString()!) != 0)
                    continue;

                if (Namer.NeedsName((int)svenFDID))
                {
                    svenMap.Add(uint.Parse(svenEntry["ID"].ToString()!), svenFDID);
                    spellFDIDs.Add(svenFDID);
                }
            }

            //var spellOutputLines = new List<string>();

            foreach (var svenEntry in svenMap)
            {
                var svenID = svenEntry.Key;
                var spellModelFDID = svenEntry.Value;

                if (!svenToKit.TryGetValue(svenID, out var svkIDs))
                    continue;

                //   spellOutputLines.Add(spellModelFDID + " (SpellVisualEffectName ID " + svenID + ")");
                foreach (var svkID in svkIDs)
                {
                    //    spellOutputLines.Add("\t SpellKitVisualID " + svkID);

                    if (!kitToVisual.TryGetValue(svkID, out var svIDs))
                        continue;

                    foreach (var svID in svIDs)
                    {
                        //       spellOutputLines.Add("\t\t SpellVisualID " + svID);

                        if (!spellVisualToSpell.TryGetValue(svID, out var svInfos))
                            continue;

                        foreach (var svInfo in svInfos)
                        {
                            if (!spellToSpellName.TryGetValue(svInfo.spellID, out var spellName))
                                continue;

                            //        spellOutputLines.Add("\t\t\t " + spellName + " (SpellID " + svInfo.spellID + ", context " + svInfo.context + ")");

                            var eventStart = svkToType[svkID];
                            if (svInfo.context == "main")
                            {
                                if (!spellNames.TryGetValue(spellModelFDID, out List<SpellEntry>? spellEntries))
                                    spellNames.Add(spellModelFDID, new List<SpellEntry>() { new SpellEntry() { SpellID = svInfo.spellID, SpellName = spellName, EventStart = eventStart } });
                                else
                                    spellEntries.Add(new SpellEntry() { SpellID = svInfo.spellID, SpellName = spellName, EventStart = eventStart });
                            }
                            else
                            {
                                if (!spellNames.TryGetValue(spellModelFDID, out List<SpellEntry>? spellEntries))
                                    spellNames.Add(spellModelFDID, new List<SpellEntry>() { new SpellEntry() { SpellID = svInfo.spellID, SpellName = spellName + "_" + svInfo.context, EventStart = eventStart } });
                                else
                                    spellEntries.Add(new SpellEntry() { SpellID = svInfo.spellID, SpellName = spellName + "_" + svInfo.context, EventStart = eventStart });
                            }
                        }
                    }
                }
            }

            var spellMissileDB = Namer.LoadDBC("SpellVisualMissile");
            if (!spellMissileDB.AvailableColumns.Contains("SpellVisualMissileSetID") || !spellMissileDB.AvailableColumns.Contains("SpellVisualEffectNameID"))
                throw new Exception("SpellVisualMissile DB2 does not contain SpellVisualMissileSetID or SpellVisualEffectNameID columns");

            var spellMissileSetToSVEN = new Dictionary<uint, List<uint>>();
            foreach (var spellMissileEntry in spellMissileDB.Values)
            {
                var spellMissileSetID = uint.Parse(spellMissileEntry["SpellVisualMissileSetID"].ToString()!);
                var svenID = uint.Parse(spellMissileEntry["SpellVisualEffectNameID"].ToString()!);
                if (!spellMissileSetToSVEN.TryGetValue(spellMissileSetID, out List<uint>? svenIDs))
                    spellMissileSetToSVEN.Add(spellMissileSetID, [svenID]);
                else
                    svenIDs.Add(svenID);
            }

            foreach (var entry in spellMissileToSpell)
            {
                if (!spellMissileSetToSVEN.TryGetValue(entry.Key, out List<uint>? svenIDs))
                    continue;

                foreach (var svenID in svenIDs)
                {
                    if (!svenMap.ContainsKey(svenID))
                        continue;

                    var spellModelFDID = svenMap[svenID];
                    foreach (var spellInfo in entry.Value)
                    {
                        if (!spellToSpellName.TryGetValue(spellInfo, out var spellName))
                            continue;

                        if (!spellNames.TryGetValue(spellModelFDID, out List<SpellEntry>? spellEntries))
                            spellNames.Add(spellModelFDID, new List<SpellEntry>() { new SpellEntry() { SpellID = spellInfo, SpellName = spellName, EventStart = 1991 } });
                        else
                            spellEntries.Add(new SpellEntry() { SpellID = spellInfo, SpellName = spellName, EventStart = 1991 });
                    }
                }

            }

            var spellClassOptionDB = Namer.LoadDBC("SpellClassOptions");
            if (!spellClassOptionDB.AvailableColumns.Contains("SpellID") || !spellClassOptionDB.AvailableColumns.Contains("SpellClassSet"))
                throw new Exception("SpellClassOptions DB2 does not contain SpellID or SpellClassSet columns");

            var classSpells = new HashSet<uint>();
            foreach (var scoEntry in spellClassOptionDB.Values)
            {
                var spellID = uint.Parse(scoEntry["SpellID"].ToString()!);
                classSpells.Add(spellID);
            }

            var journalEncounterSectionDB = Namer.LoadDBC("JournalEncounterSection");
            if (!journalEncounterSectionDB.AvailableColumns.Contains("SpellID") || !journalEncounterSectionDB.AvailableColumns.Contains("JournalEncounterID"))
                throw new Exception("JournalEncounterSection DB2 does not contain SpellID or JournalEncounterID columns");

            var encounterSpells = new HashSet<uint>();
            foreach (var jesEntry in journalEncounterSectionDB.Values)
            {
                var spellID = uint.Parse(jesEntry["SpellID"].ToString()!);
                encounterSpells.Add(spellID);
            }

            var spellModelNames = new Dictionary<uint, SpellEntry>();

            foreach (var spellNameEntry in spellNames)
            {
                var spellModelFDID = spellNameEntry.Key;
                var spellNameList = spellNameEntry.Value;
                var spellName = new SpellEntry();
                if (spellNameList.Count == 1)
                    spellName = spellNameList[0];
                else
                {

                    var spellNameDict = new Dictionary<string, int>();
                    foreach (var name in spellNameList)
                    {
                        if (!spellNameDict.TryGetValue(name.SpellName, out int value))
                            spellNameDict.Add(name.SpellName, 1);
                        else
                            spellNameDict[name.SpellName] = ++value;

                        if (encounterSpells.Contains(name.SpellID))
                            spellNameDict[name.SpellName] = 99;

                        if (classSpells.Contains(name.SpellID))
                            spellNameDict[name.SpellName] = 99;
                    }
                    var maxCount = 0;
                    foreach (var name in spellNameDict)
                    {
                        if (name.Value > maxCount)
                        {
                            maxCount = name.Value;
                            spellName = spellNameList.Where(x => x.SpellName == name.Key).First();
                        }
                    }
                }

                if (spellName.SpellName == null)
                {
                    Console.WriteLine("No name found for " + spellModelFDID);
                    continue;
                }

                spellModelNames.TryAdd(spellModelFDID, spellName);
            }

            //spellOutputLines.Add("## __ CALCULATED NAMES __ ##");

            var mapDB = Namer.LoadDBC("Map");
            var journalInstanceDB = Namer.LoadDBC("JournalInstance");
            var journalEncounterDB = Namer.LoadDBC("JournalEncounter");
            if (!journalInstanceDB.AvailableColumns.Contains("ID") || !journalInstanceDB.AvailableColumns.Contains("Name_lang"))
                throw new Exception("JournalInstance DB2 does not contain ID or Name_lang columns");

            var usedSpellNames = new HashSet<string>(Namer.IDToNameLookup.Values.Where(x => x.StartsWith("Spells/", StringComparison.OrdinalIgnoreCase)));

            foreach (var spellModelName in spellModelNames)
            {
                var spellname = spellModelName.Value.SpellName;
                var spellID = spellModelName.Value.SpellID;
                var prefix = "";

                if (encounterSpells.Contains(spellID))
                {
                    prefix = "11FX_";

                    // Figure out instance?
                    foreach (var jesEntry in journalEncounterSectionDB.Values)
                    {
                        var jesSpellID = uint.Parse(jesEntry["SpellID"].ToString()!);
                        if (jesSpellID != spellID)
                            continue;

                        var jesEncounterID = uint.Parse(jesEntry["JournalEncounterID"].ToString()!);
                        foreach (var jeEntry in journalEncounterDB.Values)
                        {
                            if (jeEntry.ID != jesEncounterID)
                                continue;

                            var jeInstanceID = uint.Parse(jeEntry["JournalInstanceID"].ToString()!);
                            foreach (var jiEntry in journalInstanceDB.Values)
                            {
                                if (jiEntry.ID != jeInstanceID)
                                    continue;

                                var mapID = int.Parse(jiEntry["MapID"].ToString()!);
                                if (mapDB.TryGetValue(mapID, out var mapRow))
                                {
                                    var mapExpansionID = int.Parse(mapRow["ExpansionID"].ToString()!);
                                    prefix = (mapExpansionID + 1) + "FX_";
                                }

                                var jiName = jiEntry["Name_lang"].ToString()!;
                                var jiNameClean = jiName.Replace(" ", "").Replace("'", "").Replace(",", "").Replace("-", "").Replace(":", "");
                                switch (jiNameClean)
                                {
                                    case "TheVenomousAbyss":
                                        jiNameClean = "UlatekRaid";
                                        break;
                                    case "LiberationofUndermine":
                                        jiNameClean = "UndermineRaid";
                                        break;
                                    case "TheVortexPinnacle":
                                        jiNameClean = "VortexPinnacle";
                                        break;
                                    case "TheNokhudOffensive":
                                        jiNameClean = "Nokhud";
                                        break;
                                    case "TheAzureVault":
                                        jiNameClean = "AzureVault";
                                        break;
                                    case "AberrustheShadowedCrucible":
                                        jiNameClean = "Aberrus";
                                        break;
                                    case "UldamanLegacyOfTyr":
                                        jiNameClean = "UldamanLOT";
                                        break;
                                    case "AlgetharAcademy":
                                        jiNameClean = "Algethar";
                                        break;
                                    case "DawnoftheInfinite":
                                        jiNameClean = "BronzeDungeon";
                                        break;
                                    case "VaultoftheIncarnates":
                                        jiNameClean = "VOTI";
                                        break;
                                    case "AmirdrassiltheDreamsHope":
                                        jiNameClean = "Amirdrassil";
                                        break;
                                    case "SepulcheroftheFirstOnes":
                                        jiNameClean = "Sepulcher";
                                        prefix = "9FX_";
                                        break;
                                }

                                var jeName = jeEntry["Name_lang"].ToString()!;
                                var jeNameClean = jeName.Replace(" ", "").Replace("'", "").Replace(",", "").Replace("-", "").Replace(":", "");
                                switch (jeNameClean)
                                {
                                    case "ChromeKingGallywix":
                                        jeNameClean = "Gallywix";
                                        break;
                                    case "MugZeeHeadsofSecurity":
                                        jeNameClean = "MugZee";
                                        break;
                                    case "SprocketmongerLockenstock":
                                        jeNameClean = "Sprocketmonger";
                                        break;
                                    case "VexieandtheGeargrinders":
                                        jeNameClean = "Vexie";
                                        break;
                                    case "ScalecommanderSarkareth":
                                        jeNameClean = "Sarkareth";
                                        break;
                                    case "TheVigilantStewardZskarn":
                                        jeNameClean = "Zskarn";
                                        break;
                                    case "TheAmalgamationChamber":
                                        jeNameClean = "Amalgamation";
                                        break;
                                    case "TheForgottenExperiments":
                                        jeNameClean = "ForgottenExperiments";
                                        break;
                                    case "KazzaratheHellforged":
                                        jeNameClean = "Kazzara";
                                        break;
                                    case "RashoktheElder":
                                        jeNameClean = "Rashok";
                                        break;
                                    case "AssaultoftheZaqali":
                                        jeNameClean = "Zaqali";
                                        break;
                                    case "RaszageththeStormEater":
                                        jeNameClean = "Raszageth";
                                        break;
                                    case "DatheaAscended":
                                        jeNameClean = "Dathea";
                                        break;
                                    case "KurogGrimtotem":
                                        jeNameClean = "Kurog";
                                        break;
                                    case "LiskanothTheFuturebane":
                                        jeNameClean = "Liskanoth";
                                        break;
                                    case "ForgemasterGorek":
                                        jeNameClean = "Gorek";
                                        break;
                                    case "MelidrussaChillworn":
                                        jeNameClean = "Melidrussa";
                                        break;
                                    case "IridikrontheStonescaled":
                                        jeNameClean = "Iridikron";
                                        break;
                                    case "ChronoLordDeios":
                                        jeNameClean = "Deios";
                                        break;
                                    case "ManifestedTimeways":
                                        jeNameClean = "Timeways";
                                        break;
                                    case "TyrtheInfiniteKeeper":
                                        jeNameClean = "Tyr";
                                        break;
                                    case "SennarththeColdBreath":
                                        jeNameClean = "Sennarth";
                                        break;
                                    case "FyrakktheBlazing":
                                        jeNameClean = "Fyrakk";
                                        break;
                                }

                                prefix += jiNameClean + "_" + jeNameClean + "_";
                                break;
                            }

                            break;
                        }
                        break;
                    }
                }
                else if (classSpells.Contains(spellID))
                {
                    prefix = "CFX_";
                    foreach (var scoEntry in spellClassOptionDB.Values)
                    {
                        var scoSpellID = uint.Parse(scoEntry["SpellID"].ToString()!);
                        if (scoSpellID != spellID)
                            continue;

                        var classSet = uint.Parse(scoEntry["SpellClassSet"].ToString()!);

                        switch (classSet)
                        {
                            case 3:
                                prefix += "Mage_";
                                break;
                            case 4:
                                prefix += "Warrior_";
                                break;
                            case 5:
                                prefix += "Warlock_";
                                break;
                            case 6:
                                prefix += "Priest_";
                                break;
                            case 7:
                                prefix += "Druid_";
                                break;
                            case 8:
                                prefix += "Rogue_";
                                break;
                            case 9:
                                prefix += "Hunter_";
                                break;
                            case 10:
                                prefix += "Paladin_";
                                break;
                            case 11:
                                prefix += "Shaman_";
                                break;
                            case 15:
                                prefix += "DeathKnight_";
                                break;
                            case 53:
                                prefix += "Monk_";
                                break;
                            case 107:
                                prefix += "DemonHunter_";
                                break;
                            case 224:
                                prefix += "Evoker_";
                                break;
                        }

                        break;
                    }
                }
                else
                {
                    prefix = "FX_";
                }

                var eventSuffix = "";

                switch (spellModelName.Value.EventStart)
                {
                    case 1:
                        eventSuffix = "_Precast";
                        break;
                    case 2:
                        eventSuffix = "_Precast";
                        break;
                    case 3:
                        eventSuffix = "_Cast";
                        break;
                    case 4:
                        eventSuffix = "_Travel";
                        break;
                    case 5:
                        eventSuffix = "_TravelE";
                        break;
                    case 6:
                        eventSuffix = "_Impact";
                        break;
                    case 7:
                        eventSuffix = "_Aura";
                        break;
                    case 8:
                        eventSuffix = "_Aura";
                        break;
                    case 9:
                        eventSuffix = "_AreaTrigger";
                        break;
                    case 11:
                        eventSuffix = "_Channel";
                        break;
                    case 12:
                        eventSuffix = "_Channel";
                        break;
                    case 13:
                        eventSuffix = "_OneShot";
                        break;
                    case 1991:
                        eventSuffix = "_Missile";
                        break;
                    default:
                        Console.WriteLine("Unknown event start " + spellModelName.Value.EventStart + " for Spell " + spellID + " (" + spellModelName.Value.SpellName + ")");
                        break;

                }

                var cleanSpellname = spellname.Replace(" ", "").Replace("'", "").Replace("-", "").Replace("[", "").Replace("]", "").Replace("(", "").Replace(")", "").Replace("\"", "").Replace(":", "").Replace(";", "").Replace("DNT", "").Replace("+", "").Replace("<", "").Replace(">", "").Replace("!", "");
                var calculatedName = "Spells/" + prefix + cleanSpellname + eventSuffix + ".m2";
                var nameSaved = false;
                var numIndex = 0;

                while (!nameSaved)
                {
                    if (!spellNamesClean.ContainsValue(calculatedName) && !usedSpellNames.Contains(calculatedName))
                    {
                        spellNamesClean.TryAdd(spellModelName.Key, calculatedName);
                        usedSpellNames.Add(calculatedName);
                        nameSaved = true;
                    }
                    else
                    {
                        numIndex++;
                        calculatedName = "Spells/" + prefix + cleanSpellname + eventSuffix + numIndex.ToString().PadLeft(2, '0') + ".m2";
                    }
                }

                // spellOutputLines.Add(spellModelName.Key + ": " + spellModelName.Value.SpellName + "(" + spellModelName.Value.SpellID + ") = " + calculatedName);
            }

            //File.WriteAllLines("spellnames.txt", spellOutputLines);

            spellsLoaded = true;
            spellLock.Exit();
        }
        public static void Name(List<uint> fileDataIDs, bool forceFullRun = false, Dictionary<uint, string>? objectModelNames = null)
        {
            var fullRun = forceFullRun;
            var m2s = fileDataIDs;

            if (m2s.Count == 0 || m2s.All(x => x == 0))
                fullRun = true;

            if (fullRun)
            {
                var mfd = Namer.LoadDBC("ModelFileData");
                if (!mfd.AvailableColumns.Contains("FileDataID"))
                    throw new Exception("ModelFileData is missing a required column");

                foreach (var entry in mfd.Values)
                {
                    m2s.Add(uint.Parse(entry["FileDataID"].ToString()!));
                }

                // Load model.blob
                using (var ms = new MemoryStream())
                {
                    try
                    {
                        var file = CASCManager.GetFileByID(764428).Result;
                        file.CopyTo(ms);
                        ms.Position = 0;

                        var bin = new BinaryReader(ms);

                        bin.BaseStream.Position += 16;
                        var size = bin.ReadUInt32();
                        var count = size / 28;
                        for (var i = 0; i < count; i++)
                        {
                            var m2fdid = bin.ReadUInt32();

                            if (!fullRun)
                            {
                                if (!m2s.Contains(m2fdid) && !Namer.IDToNameLookup.ContainsKey((int)m2fdid))
                                {
                                    Console.WriteLine("New M2 in model.blob: " + m2fdid);
                                    m2s.Add(m2fdid);
                                }
                            }
                            else
                            {
                                if (!m2s.Contains(m2fdid))
                                {
                                    Console.WriteLine("New M2 in model.blob: " + m2fdid);
                                    m2s.Add(m2fdid);
                                }
                            }

                            bin.BaseStream.Position += 24;
                        }
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("Unable to read model.blob: " + e.Message);
                    }
                }

                // Cheat to do newer models first :>
                m2s.Reverse();
            }

            var skyboxFDIDs = new HashSet<uint>();
            try
            {
                var skyboxDB = Namer.LoadDBC("LightSkybox");
                if (!skyboxDB.AvailableColumns.Contains("SkyboxFileDataID"))
                    throw new Exception("LightSkybox is missing a required column");

                foreach (var skyboxEntry in skyboxDB.Values)
                {
                    var skyboxFDID = uint.Parse(skyboxEntry["SkyboxFileDataID"].ToString()!);
                    skyboxFDIDs.Add(skyboxFDID);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Can't load skybox DB for model naming: " + e.Message);
            }

            var gameobjectFDIDs = new HashSet<uint>();
            try
            {
                var godDB = Namer.LoadDBC("GameObjectDisplayInfo");
                if (!godDB.AvailableColumns.Contains("FileDataID"))
                    throw new Exception("GameObjectDisplayInfo is missing a required column");

                foreach (var godEntry in godDB.Values)
                {
                    var goFDID = uint.Parse(godEntry["FileDataID"].ToString()!);
                    gameobjectFDIDs.Add(goFDID);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Can't load GameObjectDisplayInfo DB for model naming: " + e.Message);
            }

            var creatureFDIDs = new HashSet<uint>();
            var cmdToFDID = new Dictionary<uint, uint>();
            var fdidToCreatureName = new Dictionary<uint, List<string>>();

            try
            {
                var cmdDB = Namer.LoadDBC("CreatureModelData");
                if (!cmdDB.AvailableColumns.Contains("FileDataID") || !cmdDB.AvailableColumns.Contains("ID"))
                    throw new Exception("CreatureModelData is missing a required column");

                foreach (var cmdEntry in cmdDB.Values)
                {
                    var cmdFDID = uint.Parse(cmdEntry["FileDataID"].ToString()!);
                    var cmdID = uint.Parse(cmdEntry["ID"].ToString()!);
                    cmdToFDID.Add(cmdID, cmdFDID);
                    creatureFDIDs.Add(cmdFDID);
                }

                //var creatureDisplayInfoDB = Namer.LoadDBC("CreatureDisplayInfo");
                //if (!creatureDisplayInfoDB.AvailableColumns.Contains("ID") || !creatureDisplayInfoDB.AvailableColumns.Contains("ModelID"))
                //    throw new Exception("CreatureDisplayInfo is missing a required column");

                //foreach (var cdiEntry in creatureDisplayInfoDB.Values)
                //{
                //    var cdiID = uint.Parse(cdiEntry["ID"].ToString()!);
                //    var modelID = uint.Parse(cdiEntry["ModelID"].ToString()!);
                //    //if (Namer.displayIDToCreatureName.TryGetValue(cdiID, out var name))
                //    //{
                //    //    if (!fdidToCreatureName.ContainsKey(cmdToFDID[modelID]))
                //    //    {
                //    //        fdidToCreatureName.Add(cmdToFDID[modelID], name);
                //    //    }
                //    //}
                //}
            }
            catch (Exception e)
            {
                Console.WriteLine("Can't load Creature DBs for model naming: " + e.Message);
            }

            var groundEffectDoodadFDIDs = new HashSet<uint>();
            try
            {
                var gedDB = Namer.LoadDBC("GroundEffectDoodad");
                if (!gedDB.AvailableColumns.Contains("ModelFileID"))
                    throw new Exception("GroundEffectDoodad is missing a required column");

                foreach (var gedEntry in gedDB.Values)
                {
                    var gedFDID = uint.Parse(gedEntry["ModelFileID"].ToString()!);
                    groundEffectDoodadFDIDs.Add(gedFDID);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Can't load GroundEffectDoodad DB for model naming: " + e.Message);
            }

            Console.WriteLine("Loading spell DBs");

            // SpellVisualKitModelAttach::SpellVisualEffectNameID   => SpellVisualKitID
            // SpellVisualKitEffect::Effect (EffectType == 2)       => SpellVisualKitID

            // SpellVisual::SpellVisualMissileSetID => SpellVisualMissile
            // SpellVisualMissile::SpellVisualEffectNameID

            // SpellVisualEvent::SpellVisualKitID => SpellVisualID
            // SpellXSpellVisual::SpellVisualID => SpellID


            // TODO - Spells disabled for now, lots of misnaming
            if (false)
            {

            }

            var decorNames = new Dictionary<uint, string>();
            var decorFDIDs = new HashSet<uint>();
            // HouseDecor/Collectable M2s
            // TODO sources: spells for learning the decor
            try
            {
                var dyeableDecorIDs = new HashSet<uint>();

                var itemDB = Namer.LoadDBC("Item");
                var decorDB = Namer.LoadDBC("HouseDecor");
                if (!decorDB.AvailableColumns.Contains("ModelFileDataID") || !decorDB.AvailableColumns.Contains("Name_lang"))
                    throw new Exception("HouseDecor DB2 is missing a required column");

                var decorDyeSlotDB = Namer.LoadDBC("DecorDyeSlot");
                if (decorDyeSlotDB.AvailableColumns.Contains("HouseDecorID"))
                {
                    foreach (var ddSlotEntry in decorDyeSlotDB.Values)
                    {
                        dyeableDecorIDs.Add(uint.Parse(ddSlotEntry["HouseDecorID"].ToString()!));
                    }
                }
                else
                {
                    Console.WriteLine("DecorDyeSlot is missing HouseDecorID field, can not list dyeable decor");
                }

                dyeableDecorIDs = dyeableDecorIDs.Distinct().ToHashSet();

                var decorIDToFDID = new Dictionary<uint, uint>();
                foreach (var decorEntry in decorDB.Values)
                {
                    var decorFDID = uint.Parse(decorEntry["ModelFileDataID"].ToString()!);
                    var decorID = uint.Parse(decorEntry["ID"].ToString()!);
                    var itemID = int.Parse(decorEntry["ItemID"].ToString()!);
                    decorIDToFDID.Add(decorID, decorFDID);

                    if (dyeableDecorIDs.Contains(decorID))
                        decorFDIDs.Add(decorFDID);

                    // Try icon name first since that has a larger chance of being official
                    if (!decorNames.ContainsKey(decorFDID) && itemID != 0 && itemDB.TryGetValue(itemID, out var itemRow))
                    {
                        var iconFDID = (int)itemRow["IconFileDataID"];
                        // specifically ignore interface/icons/garrison_building_storehouse.blp
                        if (iconFDID != 975745 && iconFDID != 133454 && Namer.IDToNameLookup.TryGetValue(iconFDID, out var iconName) && !Namer.placeholderNames.Contains(iconFDID))
                            decorNames.Add(decorFDID, Path.GetFileNameWithoutExtension(iconName).Replace("INV_", "", StringComparison.OrdinalIgnoreCase));
                    }

                    // If icon approach failed check decor name for m2
                    if (!decorNames.ContainsKey(decorFDID))
                    {
                        var decorName = decorEntry["Name_lang"].ToString()!;
                        if (!decorName.Contains(".m2", StringComparison.OrdinalIgnoreCase))
                            continue;

                        decorName = decorName.Replace("[DNT]", "").Replace("[AUTOGEN]", "").Replace(".m2", "", StringComparison.OrdinalIgnoreCase).Trim();

                        if (decorFDID != 0 && !string.IsNullOrEmpty(decorName) && !decorNames.ContainsKey(decorFDID))
                            decorNames.Add(decorFDID, decorName);
                    }
                }

                var collectableInfoDB = Namer.LoadDBC("CollectableSourceInfo");
                if (!collectableInfoDB.AvailableColumns.Contains("ID") || !collectableInfoDB.AvailableColumns.Contains("HouseDecorID"))
                    throw new Exception("CollectableSourceInfo DB2 is missing a required column");

                foreach (var collectableEntry in collectableInfoDB.Values)
                {
                    var collectableDecorID = uint.Parse(collectableEntry["HouseDecorID"].ToString()!);
                    if (collectableDecorID == 0)
                        continue;

                    if (!decorIDToFDID.TryGetValue(collectableDecorID, out var collectableFDID))
                        continue;

                    if (collectableFDID == 0)
                        continue;

                    var collectableName = collectableEntry["Description"].ToString()!;
                    if (!string.IsNullOrEmpty(collectableName) && collectableName.StartsWith("House Decor:") && !decorNames.ContainsKey(collectableFDID))
                    {
                        var m2Index = collectableName.LastIndexOf(".m2", StringComparison.OrdinalIgnoreCase);
                        if (m2Index != -1)
                        {
                            var spaceIndex = collectableName.LastIndexOf(' ', m2Index);
                            if (spaceIndex != -1)
                            {
                                collectableName = collectableName.Substring(spaceIndex, m2Index - spaceIndex).Trim().Replace(".m2", "", StringComparison.OrdinalIgnoreCase);
                                decorNames.Add(collectableFDID, collectableName);
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Can't load HouseDecor DB for model naming: " + e.Message);
            }

            var itemAppearance = Namer.LoadDBC("ItemAppearance");
            var itemModelNames = new Dictionary<uint, string>();

            var itemFDIDs = new HashSet<uint>();

            if (fullRun)
            {
                try
                {
                    var mfdDict = new Dictionary<uint, List<uint>>();

                    var mfdDB = Namer.LoadDBC("ModelFileData");
                    if (!mfdDB.AvailableColumns.Contains("FileDataID") || !mfdDB.AvailableColumns.Contains("ModelResourcesID"))
                        throw new Exception("ModelFileData does not contain a required column");

                    foreach (var mfdEntry in mfdDB.Values)
                    {
                        var mfdID = uint.Parse(mfdEntry["ModelResourcesID"].ToString()!);
                        var mfdFDID = uint.Parse(mfdEntry["FileDataID"].ToString()!);
                        if (!mfdDict.TryGetValue(mfdID, out List<uint>? mfdFDIDs))
                        {
                            mfdDict.Add(mfdID, new List<uint>() { mfdFDID });
                        }
                        else
                        {
                            mfdFDIDs.Add(mfdFDID);
                        }
                    }

                    var cfdDB = Namer.LoadDBC("ComponentModelFileData");
                    if (!cfdDB.AvailableColumns.Contains("ID") || !cfdDB.AvailableColumns.Contains("RaceID") || !cfdDB.AvailableColumns.Contains("GenderIndex"))
                        throw new Exception("ComponentModelFileData does not contain a required column");

                    var idiDB = Namer.LoadDBC("ItemDisplayInfo");
                    var chrRaces = Namer.LoadDBC("ChrRaces");
                    var racePrefix = new Dictionary<uint, string>();
                    foreach (dynamic chrRaceEntry in chrRaces.Values)
                    {
                        racePrefix.Add(uint.Parse(chrRaceEntry.ID.ToString()), chrRaceEntry.ClientPrefix.ToString());
                    }

                    foreach (var cfdEntry in cfdDB.Values)
                    {
                        var cfdFDID = uint.Parse(cfdEntry["ID"].ToString()!);
                        itemFDIDs.Add(cfdFDID);
                    }

                    var itemAppearanceIDIToIconMap = new Dictionary<uint, uint>();
                    foreach (dynamic iaRow in itemAppearance.Values)
                    {
                        var idiID = uint.Parse(iaRow.ItemDisplayInfoID.ToString());
                        if (idiID == 0)
                            continue;

                        itemAppearanceIDIToIconMap.TryAdd(idiID, uint.Parse(iaRow.DefaultIconFileDataID.ToString()));
                    }

                    foreach (var idiEntry in idiDB.Values)
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            var modelRes = ((uint[])idiEntry["ModelResourcesID"])[i];
                            if (mfdDict.TryGetValue(modelRes, out var itemM2FDIDs))
                            {
                                foreach (var itemM2FDID in itemM2FDIDs)
                                    itemFDIDs.Add(itemM2FDID);

                                foreach (var itemM2FDID in itemM2FDIDs)
                                {
                                    if (itemM2FDID == 0)
                                        continue;

                                    if (itemModelNames.ContainsKey(itemM2FDID))
                                        continue;

                                    var itemModelIsNamed = true;

                                    if (Namer.IDToNameLookup.TryGetValue((int)itemM2FDID, out var currentItemFilename))
                                    {
                                        if (Namer.placeholderNames.Contains((int)itemM2FDID))
                                        {
                                            // Is unnamed
                                            itemModelIsNamed = false;
                                        }
                                    }
                                    else
                                    {
                                        // Is unnamed
                                        itemModelIsNamed = false;
                                    }

                                    if (!itemModelIsNamed)
                                    {
                                        uint iconFDID = 0;

                                        if (itemAppearanceIDIToIconMap.TryGetValue(uint.Parse(idiEntry["ID"].ToString()!), out var iconFDIDFromMap))
                                            iconFDID = iconFDIDFromMap;

                                        if (iconFDID != 0 && iconFDID != 136235 && Namer.IDToNameLookup.TryGetValue((int)iconFDID, out var iconFileName))
                                        {
                                            var cleanedName = iconFileName.ToLower().Replace("\\", "/").Replace("interface/icons/inv_", "").Replace("interface/icons/ivn_", "").Replace("interface/icons/", "").Replace(".blp", "").Replace(" ", "").Trim();

                                            if (iconFileName.Contains("questionmark", StringComparison.OrdinalIgnoreCase) || iconFileName.Equals("interface/icons/temp.blp", StringComparison.OrdinalIgnoreCase) || iconFileName.Contains(iconFDID.ToString(), StringComparison.OrdinalIgnoreCase))
                                                continue;

                                            Console.WriteLine("!!! Unnamed item M2 " + itemM2FDID + " has an icon with name " + cleanedName);
                                            if (cfdDB.TryGetValue(int.Parse(itemM2FDID.ToString()), out var cfdRow))
                                            {
                                                // Console.WriteLine(itemM2FDID.ToString() + " is for race " + cfdRow["RaceID"].ToString() + " " + cfdRow["GenderIndex"].ToString() + " sex " + cfdRow["GenderIndex"].ToString()  + " pos " + cfdRow["PositionIndex"].ToString());

                                                var cfdSuffixedName = GetCFDSuffixedName(cfdRow, racePrefix, cleanedName);
                                                if (cfdSuffixedName != "")
                                                {
                                                    itemModelNames.Add(itemM2FDID, cfdSuffixedName);
                                                }
                                                else
                                                {
                                                    Console.WriteLine("Got empty cfd suffix for " + itemM2FDID + " " + cleanedName);
                                                }
                                            }
                                            else
                                            {
                                                itemModelNames.Add(itemM2FDID, cleanedName);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    foreach (var itemFDID in itemFDIDs)
                    {
                        var itemModelIsNamed = true;

                        if (Namer.IDToNameLookup.TryGetValue((int)itemFDID, out var currentItemFilename))
                        {
                            if (Namer.placeholderNames.Contains((int)itemFDID))
                            {
                                // Is unnamed
                                itemModelIsNamed = false;
                            }
                        }
                        else
                        {
                            // Is unnamed
                            itemModelIsNamed = false;
                        }

                        if (itemModelIsNamed || itemModelNames.ContainsKey(itemFDID))
                            continue;

                        if (cfdDB.TryGetValue(int.Parse(itemFDID.ToString()), out var cfdRow))
                        {
                            var cleanedName = itemFDID.ToString();
                            var cfdSuffixedName = GetCFDSuffixedName(cfdRow, racePrefix, cleanedName);
                            if (cfdSuffixedName != "")
                            {
                                itemModelNames.Add(itemFDID, cfdSuffixedName);
                            }
                            else
                            {
                                Console.WriteLine("Got empty cfd suffix for " + itemFDID);
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("Can't load item data for model naming: " + e.Message + " " + e.StackTrace);
                }
            }

            var unkPrefixes = new Dictionary<string, int>();

            var m2Counter = 0;
            foreach (var fdid in m2s)
            {
                fileDataID = fdid;
                var encrypted = false;

                if (m2Counter % 4000 == 0)
                    Console.WriteLine("Processed " + m2Counter + "/" + m2s.Count + " M2s");

                m2Counter++;

                if (!CASCManager.FileExists((int)fdid))
                    continue;

                using (var ms = new MemoryStream())
                {
                    try
                    {
                        var file = CASCManager.GetFileByID(fdid).Result;
                        file.CopyTo(ms);
                        ms.Position = 0;

                        var bin = new BinaryReader(ms);
                        if (bin.ReadUInt64() == 0)
                            encrypted = true;

                        ms.Position = 0;
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine(e.Message);
                        continue;
                    }

                    M2Model m2 = new M2Model();
                    var overrideName = false;
                    var forceOverrideName = false;

                    if (Namer.ForceRename.Contains(fdid))
                    {
                        overrideName = true;
                        forceOverrideName = true;
                    }

                    try
                    {
                        if (!encrypted)
                            m2 = ParseM2(ms);

                        if (encrypted == false && m2.name != null && !string.IsNullOrWhiteSpace(m2.name) && !int.TryParse(m2.name, out _))
                        {
                            currentModelName = m2.name;
                        }
                        else if (Namer.IDToNameLookup.TryGetValue((int)fdid, out var existingName) && !Namer.placeholderNames.Contains((int)fdid))
                        {
                            currentModelName = Path.GetFileNameWithoutExtension(existingName);
                        }
                        else if (itemModelNames.TryGetValue(fdid, out currentModelName!))
                        {
                            Console.WriteLine("Found item name based on icons: " + currentModelName);
                        }
                        else if (decorNames.TryGetValue(fdid, out currentModelName!))
                        {

                        }
                        //else if (spellNamesClean.TryGetValue(fdid, out currentModelName))
                        //{
                        //    currentModelName = Path.GetFileNameWithoutExtension(currentModelName);
                        //    Console.WriteLine("Found spell name: " + currentModelName);
                        //}
                        //else if (Namer.ForceRename.Contains(fdid) && Namer.IDToNameLookup.TryGetValue(fileDataID, out existingName))
                        //{
                        //    currentModelName = Path.GetFileNameWithoutExtension(existingName);
                        //}
                        else if (objectModelNames != null && objectModelNames.Count > 0 && objectModelNames.TryGetValue(fdid, out var objectName))
                        {
                            Console.WriteLine("Found object name " + objectName + " for FDID " + fdid);
                            Namer.placeholderNames.Add((int)fdid);
                            overrideName = true;
                            currentModelName = objectName;
                        }
                        else if (fdidToCreatureName.TryGetValue(fdid, out var creatureNames))
                        {
                            Console.WriteLine("Found creature names " + string.Join(", ", creatureNames) + " for FDID " + fdid);
                            currentModelName = creatureNames[0];
                        }
                        else
                        {
                            currentModelName = fileDataID.ToString();
                        }

                        var folder = "";

                        if (
                            !Namer.IDToNameLookup.ContainsKey((int)fdid) || (m2.name != null && !m2.name.Equals(Path.GetFileNameWithoutExtension(Namer.IDToNameLookup[(int)fdid]), StringComparison.OrdinalIgnoreCase) || Namer.placeholderNames.Contains((int)fdid))
                            )
                        {
                            // Time to figure out a name!

                            if (Namer.placeholderNames.Contains((int)fdid))
                                overrideName = true;

                            string[] splitModelName;

                            if (encrypted == false && m2.name != null && !int.TryParse(m2.name, out _))
                            {
                                splitModelName = m2.name.ToLower().Split('_');
                            }
                            else
                            {
                                splitModelName = currentModelName.ToLower().Split('_');
                            }

                            switch (splitModelName[0])
                            {
                                // DOODADS
                                // 13.0
                                case "13ti":
                                    folder = "World/Expansion12/Doodads/Titan";
                                    break;

                                // 12.0
                                case "12ti":
                                    folder = "World/Expansion11/Doodads/Titan";
                                    break;
                                case "12ds":
                                    folder = "World/Expansion11/Doodads/Deepskar";
                                    break;
                                case "12cor":
                                    folder = "World/Expansion11/Doodads/WorldCore";
                                    break;
                                case "12ph":
                                    folder = "World/Expansion11/Doodads/PlayerHousing";
                                    break;
                                case "12xp":
                                    folder = "World/Expansion11/Doodads/Generic";
                                    break;
                                case "12elw":
                                    folder = "World/Expansion11/Doodads/Elwynn";
                                    break;
                                case "12dur":
                                    folder = "World/Expansion11/Doodads/Durotar";
                                    break;
                                case "12be":
                                    folder = "World/Expansion11/Doodads/BloodElf";
                                    break;
                                case "12tr":
                                    folder = "World/Expansion11/Doodads/Troll";
                                    break;
                                case "12vd":
                                    folder = "World/Expansion11/Doodads/Void";
                                    break;
                                case "12fn":
                                    folder = "World/Expansion11/Doodads/Fungarian";
                                    break;
                                case "12pm":
                                    folder = "World/Expansion11/Doodads/Primitive";
                                    break;
                                case "12ru":
                                    folder = "World/Expansion11/Doodads/Rutaani";
                                    break;
                                case "12ve":
                                    folder = "World/Expansion11/Doodads/VoidElf";
                                    break;
                                case "12du":
                                    folder = "World/Expansion11/Doodads/Dungeon";
                                    break;
                                case "12sn":
                                    folder = "World/Expansion11/Doodads/Snakoid";
                                    break;
                                case "12zam":
                                    folder = "World/Expansion11/Doodads/Swamp";
                                    break;

                                // 11.0
                                case "11we":
                                    folder = "World/Expansion10/Doodads/WildElves";
                                    break;
                                case "11fx":
                                    folder = "spells";
                                    break;
                                case "11at":
                                case "11ar":
                                    folder = "World/Expansion10/Doodads/Arathor";
                                    break;
                                case "11nb":
                                case "11nrb":
                                    folder = "World/Expansion10/Doodads/Nerubian";
                                    break;
                                case "11xp":
                                    folder = "World/Expansion10/Doodads";
                                    break;
                                case "11du":
                                    folder = "World/Expansion10/Doodads/Dungeon";
                                    break;
                                case "11eti":
                                case "11ea":
                                    folder = "World/Expansion10/Doodads/Earthen";
                                    break;
                                case "11ko":
                                    folder = "World/Expansion10/Doodads/Kobold";
                                    break;
                                case "11go":
                                    folder = "World/Expansion10/Doodads/Goblin";
                                    break;

                                // 10.0
                                case "10xp":
                                    folder = "World/Expansion09/Doodads";
                                    break;
                                case "10hgl":
                                    folder = "World/Expansion09/Doodads/highlands";
                                    break;
                                case "10pm":
                                    folder = "World/Expansion09/Doodads/primalist";
                                    break;
                                case "10dg":
                                    folder = "World/Expansion09/Doodads/dragon";
                                    break;
                                case "10gl":
                                    folder = "World/Expansion09/Doodads/gnoll";
                                    break;
                                case "10fx":
                                    folder = "spells";
                                    break;
                                case "10gsl":
                                    folder = "World/Expansion09/Doodads/grasslands";
                                    break;
                                case "10du":
                                    folder = "World/Expansion09/Doodads/dungeon";
                                    break;
                                case "10ts":
                                    folder = "World/Expansion09/Doodads/tuskarr";
                                    break;
                                case "10can":
                                    folder = "World/Expansion09/Doodads/volcanic";
                                    break;
                                case "10dj":
                                    folder = "World/Expansion09/Doodads/djaradin";
                                    break;
                                case "10rq":
                                    folder = "World/Expansion09/Doodads/reliquary";
                                    break;
                                case "10el":
                                    folder = "World/Expansion09/Doodads/explorersleague";
                                    break;
                                case "10ti":
                                    folder = "World/Expansion09/Doodads/titan";
                                    break;
                                case "10ct":
                                    folder = "World/Expansion09/Doodads/centaur";
                                    break;
                                case "10gr":
                                    folder = "World/Expansion09/Doodads/gorloc";
                                    break;
                                case "10be":
                                    folder = "World/Expansion09/Doodads/bloodelf";
                                    break;
                                case "10ne":
                                    folder = "World/Expansion09/Doodads/nightelf";
                                    break;
                                case "10sp":
                                    folder = "World/Expansion09/Doodads/spider";
                                    break;
                                case "10mp":
                                    folder = "World/Expansion09/Doodads/molepeople";
                                    break;
                                case "10ed":
                                    folder = "World/Expansion09/Doodads/emeralddream";
                                    break;
                                case "10oc":
                                    folder = "World/Expansion09/Doodads/Orc";
                                    break;
                                //10dks

                                // 9.0
                                case "9fx":
                                    folder = "World/Expansion08/Doodads/fx";
                                    break;
                                case "9xp":
                                    folder = "World/Expansion08/Doodads";
                                    break;
                                case "9mal":
                                    folder = "World/Expansion08/Doodads/maldraxxus";
                                    break;
                                case "9cas":
                                    folder = "World/Expansion08/Doodads/castlezone";
                                    break;
                                case "9mw":
                                case "9maw":
                                    folder = "World/Expansion08/Doodads/maw";
                                    break;
                                case "9du":
                                    folder = "World/Expansion08/Doodads/dungeon";
                                    break;
                                case "9bo":
                                    folder = "World/Expansion08/Doodads/broker";
                                    break;
                                case "9mxt":
                                    folder = "World/Expansion08/Doodads/korthia";
                                    break;
                                case "9nc":
                                    folder = "World/Expansion08/Doodads/necro";
                                    break;
                                case "9hu":
                                    folder = "World/Expansion08/Doodads/human";
                                    break;
                                case "9ob":
                                case "9ori":
                                    folder = "World/Expansion08/Doodads/oribos";
                                    break;
                                case "9pln":
                                    folder = "World/Expansion08/Doodads/babylonzone";
                                    break;
                                case "9vm":
                                    folder = "World/Expansion08/Doodads/vampire";
                                    break;
                                case "9vl":
                                    folder = "World/Expansion08/Doodads/valkyr";
                                    break;
                                case "9prg":
                                case "9pg":
                                    folder = "World/Expansion08/Doodads/progenitor";
                                    break;
                                case "9ard":
                                    folder = "World/Expansion08/Doodads/ardenweald";
                                    break;
                                case "9fa":
                                    folder = "World/Expansion08/Doodads/fae";
                                    break;

                                // 8.0
                                case "8fx":
                                    folder = "World/Expansion07/Doodads/fx";
                                    break;
                                case "8riv":
                                    folder = "World/Expansion07/Doodads/riverzone";
                                    break;
                                case "8xp":
                                    folder = "World/Expansion07/Doodads";
                                    break;
                                case "8bl":
                                    folder = "World/Expansion07/Doodads/blackempire";
                                    break;
                                case "8nzo":
                                    folder = "World/Expansion07/Doodads/nzothraid";
                                    break;
                                case "8tr":
                                    // TODO
                                    break;

                                // 7.0
                                case "7vr":
                                    folder = "World/Expansion06/Doodads/Vrykul";
                                    break;
                                case "7ne":
                                    folder = "World/Expansion06/Doodads/NightElf";
                                    break;
                                case "7nb":
                                    folder = "World/Expansion06/Doodads/Nightborn";
                                    break;
                                case "7du":
                                    folder = "World/Expansion06/Doodads/Dungeon";
                                    break;
                                case "7fx":
                                    folder = "World/Expansion06/Doodads/fx";
                                    break;
                                case "7hm":
                                    folder = "World/Expansion06/Doodads/Highmountain";
                                    break;
                                case "7sr":
                                    folder = "World/Expansion06/Doodads/Suramar";
                                    break;
                                case "7dl":
                                    folder = "World/Expansion06/Doodads/Dalaran";
                                    break;
                                case "7bs":
                                    folder = "World/Expansion06/Doodads/BrokenShore";
                                    break;
                                case "7lg":
                                    folder = "World/Expansion06/Doodads/Legion";
                                    break;
                                case "7fk":
                                    folder = "World/Expansion06/Doodads/Forsaken";
                                    break;
                                case "7af":
                                    folder = "World/Expansion06/Doodads/Artifact";
                                    break;
                                case "7sw":
                                    folder = "World/Expansion06/Doodads/Stormwind";
                                    break;
                                case "7xp":
                                    folder = "World/Expansion06/Doodads";
                                    break;

                                // 6.0
                                case "6fx":
                                    folder = "World/Expansion05/Doodads/fx";
                                    break;
                                case "6fw":
                                    folder = "World/Expansion05/Doodads/FrostwindDesert/Doodads";
                                    break;
                                case "6og":
                                    folder = "World/Expansion05/Doodads/Ogre";
                                    break;
                                case "6ar":
                                    folder = "World/Expansion05/Doodads/Ashrand";
                                    break;
                                case "6hu":
                                    folder = "World/Expansion05/Doodads/Human";
                                    break;
                                case "6tj":
                                    folder = "World/Expansion05/Doodads/TanaanJungle";
                                    break;
                                case "6dr":
                                    folder = "World/Expansion05/Doodads/Draenei";
                                    break;
                                case "6du":
                                    folder = "World/Expansion05/Doodads/Dungeon";
                                    break;
                                case "6ak":
                                    folder = "World/Expansion05/Doodads/Arakkoa";
                                    break;
                                case "6oc":
                                    folder = "World/Expansion05/Doodads/OrcClans";
                                    break;
                                case "6or":
                                    folder = "World/Expansion05/Doodads/Orc";
                                    break;

                                // GOOBERS
                                case "g":
                                    folder = "world/goober/";
                                    break;

                                // SPELLS
                                case "fx":
                                case "cfx":
                                    folder = "spells";
                                    break;

                                // UI
                                case "ui":
                                    folder = "interface/glues/models";
                                    break;

                                // ITEMS
                                case "armor":
                                case "mail":
                                case "cloth":
                                case "leather":
                                case "chest":
                                case "pant":
                                case "plate":
                                case "belt":
                                case "robe":
                                case "feet":
                                case "boot":
                                case "boots":
                                case "glove":
                                case "gloves":
                                case "crown":
                                case "hand":
                                case "quiver":
                                case "collection":
                                case "collections":
                                case "flowercrown":
                                case "mask":
                                case "monocle":
                                case "bracelete":
                                case "bracelet":
                                case "drustmask":
                                case "tuskarrboots":
                                    folder = "Item/ObjectComponents/collections";
                                    break;
                                case "cape":
                                    folder = "Item/ObjectComponents/cape";
                                    break;
                                case "helm":
                                case "helmet":
                                    folder = "Item/ObjectComponents/head";
                                    break;
                                case "lshoulder":
                                case "rshoulder":
                                case "shoulder":
                                    folder = "Item/ObjectComponents/shoulder";
                                    break;
                                case "buckler":
                                case "shield":
                                    folder = "Item/ObjectComponents/shield";
                                    break;
                                case "buckle":
                                    folder = "Item/ObjectComponents/waist";
                                    break;
                                case "axe":
                                case "bow":
                                case "crossbow":
                                case "glaive":
                                case "firearm":
                                case "knife":
                                case "mace":
                                case "polearm":
                                case "offhand":
                                case "stave":
                                case "staff":
                                case "sword":
                                case "thrown":
                                case "hammer":
                                case "spear":
                                case "wand":
                                case "misc":
                                case "enchanting":
                                    folder = "Item/ObjectComponents/weapon";
                                    break;
                                case "arrow":
                                case "bullet":
                                    folder = "Item/ObjectComponents/ammo";
                                    break;
                                default:
                                    if (!unkPrefixes.TryGetValue(splitModelName[0], out int prefixCount))
                                    {
                                        unkPrefixes.Add(splitModelName[0], 1);
                                    }
                                    else
                                    {
                                        unkPrefixes[splitModelName[0]] = ++prefixCount;
                                    }
                                    if (!int.TryParse(splitModelName[0], out _))
                                    {
                                        Console.WriteLine("Unknown prefix: " + splitModelName[0] + " for name " + m2.name);
                                    }
                                    break;
                            }

                            // Override to nodxt/detail if ground effect doodad
                            if (groundEffectDoodadFDIDs.Contains(fdid))
                                folder = "models/world/nodxt/detail";

                            // No prefix found, so a creature?
                            if (folder == "" || folder.StartsWith("models"))
                            {
                                if (creatureFDIDs.Contains(fdid))
                                {
                                    if (currentModelName.All(char.IsDigit))
                                    {
                                        folder = "models/creature/unk_" + NewFileManager.GetExpansionForFileDataID(fdid) + "_" + currentModelName;
                                    }
                                    else
                                    {
                                        folder = "models/creature/" + currentModelName;
                                    }
                                }
                                else if (groundEffectDoodadFDIDs.Contains(fdid))
                                {
                                    folder = "models/world/nodxt/detail";
                                }
                                else if (gameobjectFDIDs.Contains(fdid))
                                {
                                    if (currentModelName.All(char.IsDigit))
                                    {
                                        folder = "models/world/unk_" + NewFileManager.GetExpansionForFileDataID(fdid) + "_" + currentModelName.ToLower();
                                    }
                                    else
                                    {
                                        folder = "models/world/" + currentModelName.ToLower();
                                    }
                                }
                                else if (itemFDIDs.Contains(fdid))
                                {
                                    folder = "models/item/unk_" + NewFileManager.GetExpansionForFileDataID(fdid) + "_" + currentModelName.ToLower();
                                }
                                else if (spellFDIDs.Contains(fdid))
                                {
                                    //if (spellNamesClean.ContainsKey(fdid))
                                    //{

                                    //}
                                    //else
                                    //{
                                    folder = "models/spells/unk_" + NewFileManager.GetExpansionForFileDataID(fdid) + "_" + currentModelName.ToLower();
                                    //}
                                }
                                else
                                {
                                    folder = "models/unknown/unk_" + NewFileManager.GetExpansionForFileDataID(fdid) + "_" + currentModelName.ToLower();
                                }
                            }
                        }
                        else
                        {
                            folder = Path.GetDirectoryName(Namer.IDToNameLookup[(int)fdid])!.Replace("\\", "/");
                        }

                        //if (Namer.ForceRename.Contains(fdid) && Namer.IDToNameLookup.TryGetValue(fileDataID, out var existingFolder))
                        //{
                        //    folder = Path.GetDirectoryName(existingFolder);
                        //}

                        if ((fdid != 395900 && fdid != 527723) && skyboxFDIDs.Contains(fdid) && !folder.Equals("environments/stars", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("Encountered skybox " + fdid + " in folder " + folder + ", forcing rename");
                            folder = "models/environments/stars";
                            overrideName = true;
                        }

                        if (overrideCheck(overrideName, fdid, forceOverrideName, folder + "/" + currentModelName + ".m2"))
                            NewFileManager.AddNewFile(fdid, folder + "/" + currentModelName + ".m2", true, forceOverrideName);

                        if (encrypted)
                            continue;

                        if (overrideCheck(overrideName, m2.physFileID, forceOverrideName, folder + "/" + currentModelName + ".phys"))
                            NewFileManager.AddNewFile(m2.physFileID, folder + "/" + currentModelName + ".phys", true, forceOverrideName);

                        if (overrideCheck(overrideName, m2.skelFileID, forceOverrideName, folder + "/" + currentModelName + ".skel"))
                            NewFileManager.AddNewFile(m2.skelFileID, folder + "/" + currentModelName + ".skel", true, forceOverrideName);

                        if (m2.skelFileID != 0)
                            Skel.Name(m2.skelFileID, currentModelName, folder, overrideName);

                        if (currentModelName != "7XP_Waterfall_Top" && currentModelName != "SpellVisualPlaceholder")
                        {
                            var M2baseName = Path.GetFileNameWithoutExtension(Namer.IDToNameLookup[(int)fdid]);
                            if (!M2baseName.Equals(currentModelName, StringComparison.OrdinalIgnoreCase) && !folder.StartsWith("item", StringComparison.OrdinalIgnoreCase))
                                NewFileManager.AddNewFile(fdid, folder + "/" + currentModelName + ".m2", overrideCheck(overrideName, fdid, forceOverrideName, folder + "/" + currentModelName + ".m2"), forceOverrideName);
                        }

                        if (m2.skinFileDataIDs != null)
                        {
                            for (var i = 0; i < m2.skinFileDataIDs.Length; i++)
                            {
                                if (i > (m2.nViews - 1))
                                {
                                    var lodSkinName = folder + "/" + currentModelName + "_lod" + (i - m2.nViews + 1).ToString().PadLeft(2, '0') + ".skin";
                                    if (overrideCheck(overrideName, m2.skinFileDataIDs[i], forceOverrideName, lodSkinName))
                                    {
                                        NewFileManager.AddNewFile(m2.skinFileDataIDs[i], lodSkinName, true, forceOverrideName);
                                    }
                                }
                                else
                                {
                                    var skinName = folder + "/" + currentModelName + i.ToString().PadLeft(2, '0') + ".skin";
                                    if (overrideCheck(overrideName, m2.skinFileDataIDs[i], forceOverrideName, skinName))
                                    {
                                        NewFileManager.AddNewFile(m2.skinFileDataIDs[i], skinName, true, forceOverrideName);
                                    }
                                }
                            }
                        }

                        if (m2.textureFileDataIDs != null)
                        {
                            for (var i = 0; i < m2.textureFileDataIDs.Length; i++)
                            {
                                if (m2.textureFileDataIDs[i] == 0)
                                    continue;

                                if (!Namer.NeedsName((int)m2.textureFileDataIDs[i]))
                                    continue;

                                var phTextureName = folder + "/" + currentModelName + "_" + m2.textureFileDataIDs[i] + ".blp";
                                if (overrideCheck(overrideName, m2.textureFileDataIDs[i], forceOverrideName, phTextureName))
                                    NewFileManager.AddNewFile(m2.textureFileDataIDs[i], phTextureName, true, forceOverrideName);
                            }
                        }

                        // Dye texture naming
                        if (
                            m2.skinFileDataIDs != null && m2.skinFileDataIDs.Length > 0 &&
                            m2.textureFileDataIDs != null && m2.textureFileDataIDs.Length > 0 &&
                            decorFDIDs.Contains(fdid))
                        {
                            var blizzSubmeshTextureList = new Dictionary<short, (uint ChannelMap, uint InfluenceMap)>();

                            using (var skinMS = CASCManager.GetFileByID(m2.skinFileDataIDs[0]).Result)
                            using (var bin = new BinaryReader(skinMS))
                            {
                                var header = new string(bin.ReadChars(4));
                                if (header != "SKIN")
                                {
                                    Console.WriteLine("Invalid SKIN file!");
                                }

                                var nIndices = bin.ReadUInt32();
                                var ofsIndices = bin.ReadUInt32();
                                var nTriangles = bin.ReadUInt32();
                                var ofsTriangles = bin.ReadUInt32();
                                var nProperties = bin.ReadUInt32();
                                var ofsProperties = bin.ReadUInt32();
                                var nSubmeshes = bin.ReadUInt32();
                                var ofsSubmeshes = bin.ReadUInt32();
                                var nBatches = bin.ReadUInt32();
                                var ofsBatches = bin.ReadUInt32();

                                bin.BaseStream.Position = ofsBatches;
                                for (var i = 0; i < nBatches; i++)
                                {
                                    var flags = bin.ReadByte();
                                    var priorityPlane = bin.ReadByte();
                                    var shaderID = bin.ReadUInt16();
                                    var skinSectionIndex = bin.ReadInt16();
                                    var flags2 = bin.ReadUInt16();
                                    var colorIndex = bin.ReadUInt16();
                                    var materialINdex = bin.ReadUInt16();
                                    var materialLayer = bin.ReadUInt16();
                                    var batchTextureCount = bin.ReadUInt16();
                                    var textureComboIndex = bin.ReadUInt16();
                                    var textureCoordComboIndex = bin.ReadInt16();
                                    if (textureCoordComboIndex != -1)
                                    {
                                        if (textureCoordComboIndex + 1 >= m2.textureFileDataIDs.Length)
                                            Console.WriteLine("\tWARN: Missing texture coord combo for submesh " + skinSectionIndex);
                                        else
                                            blizzSubmeshTextureList[skinSectionIndex] = (m2.textureFileDataIDs[textureCoordComboIndex], m2.textureFileDataIDs[textureCoordComboIndex + 1]);
                                    }
                                    var textureWeightComboIndex = bin.ReadUInt16();
                                    var textureTransformComboIndex = bin.ReadUInt16();
                                }
                            }

                            var uniqueTextureCombos = m2.textureCombos!.Distinct().ToHashSet();

                            if (m2.textureFileDataIDs.Length != uniqueTextureCombos.Count)
                            {
                                var m2ParticleTextures = m2.particleTextures != null ? m2.particleTextures.ToList() : new List<uint>();
                                var m2TexturesWithFlags = m2.texturesWithFlags != null ? m2.texturesWithFlags.ToList() : new List<uint>();

                                for (var i = 0; i < m2.textureFileDataIDs.Length; i++)
                                {
                                    var textureFDID = m2.textureFileDataIDs[i];

                                    if (uniqueTextureCombos.Contains((short)i))
                                        continue;

                                    if (m2TexturesWithFlags.Contains((uint)i))
                                        continue;

                                    if (m2ParticleTextures.Contains((uint)i))
                                        continue;

                                    foreach (var submesh in blizzSubmeshTextureList)
                                    {
                                        if (textureFDID == submesh.Value.ChannelMap)
                                        {
                                            if (Namer.IDToNameLookup.TryGetValue((int)submesh.Value.ChannelMap, out var currentChannelName) && !Namer.placeholderNames.Contains((int)submesh.Value.ChannelMap))
                                                continue;

                                            var overrideCurrent = !currentChannelName!.Contains("DyeColorMap");

                                            if (overrideCheck(overrideName, submesh.Value.ChannelMap, forceOverrideName))
                                                NewFileManager.AddNewFile(submesh.Value.ChannelMap, folder + "/" + currentModelName + "_DyeColorMap_" + submesh.Value.ChannelMap + ".blp", true, overrideCurrent);
                                        }

                                        if (textureFDID == submesh.Value.InfluenceMap)
                                        {
                                            if (Namer.IDToNameLookup.TryGetValue((int)submesh.Value.InfluenceMap, out var currentInfluenceName) && !Namer.placeholderNames.Contains((int)submesh.Value.InfluenceMap))
                                                continue;

                                            var overrideCurrent = !currentInfluenceName!.Contains("DyeInfluenceMap");

                                            if (overrideCheck(overrideName, submesh.Value.InfluenceMap, forceOverrideName))
                                                NewFileManager.AddNewFile(submesh.Value.InfluenceMap, folder + "/" + currentModelName + "_DyeInfluenceMap_" + submesh.Value.InfluenceMap + ".blp", true, overrideCurrent);
                                        }
                                    }
                                }
                            }
                        }

                        if (m2.animFileDataIDs != null)
                        {
                            for (var i = 0; i < m2.animFileDataIDs.Length; i++)
                            {
                                var anim = m2.animFileDataIDs[i];
                                if (anim.fileDataID == 0)
                                    continue;

                                var animName = folder + "/" + currentModelName + anim.animID.ToString().PadLeft(4, '0') + "-" + anim.subAnimID.ToString().PadLeft(2, '0') + ".anim";
                                if (overrideCheck(overrideName, anim.fileDataID, forceOverrideName, animName))
                                    NewFileManager.AddNewFile(anim.fileDataID, animName, true, forceOverrideName);
                            }
                        }

                        if (m2.boneFileDataIDs != null)
                        {
                            for (var i = 0; i < m2.boneFileDataIDs.Length; i++)
                            {
                                if (m2.boneFileDataIDs[i] == 0)
                                    continue;

                                var boneName = folder + "/" + currentModelName + "_" + m2.boneFileDataIDs[i] + ".bone";
                                if (overrideCheck(overrideName, m2.boneFileDataIDs[i], forceOverrideName, boneName))
                                    NewFileManager.AddNewFile(m2.boneFileDataIDs[i], boneName, true, forceOverrideName);
                            }
                        }

                        // TODO: Particles?

                        if (m2.events != null)
                        {
                            for (var i = 0; i < m2.events.Length; i++)
                            {
                                var ev = m2.events[i];
                                var soundType = "";
                                switch (ev.identifier)
                                {
                                    case "$CSD":
                                        soundType = "csd";
                                        break;
                                    case "$DSL":
                                        soundType = "loop";
                                        break;
                                    case "$DSO":
                                        soundType = "oneshot";
                                        break;
                                    case "$SND":
                                        soundType = "custom";
                                        break;
                                }

                                if (soundType != "")
                                {
                                    foreach (var soundKitFDID in SoundKitHelper.GetFDIDsByKitID(ev.data))
                                    {
                                        var soundName = "sound/doodad/go_" + currentModelName + "_" + soundType + "_" + soundKitFDID + ".ogg";
                                        if (overrideCheck(overrideName, (uint)soundKitFDID, forceOverrideName, soundName))
                                            NewFileManager.AddNewFile(soundKitFDID, soundName, true, forceOverrideName);
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine("Error reading M2:" + e.Message + "\n" + e.StackTrace);
                        continue;
                    }
                }
            }

            if (unkPrefixes.Count > 0)
            {
                var orderedUnkPrefixes = unkPrefixes.OrderBy(x => x.Value).ToDictionary(x => x.Key, x => x.Value);
                Console.WriteLine("Most unnamed prefixes (with more than 1 occurence):");
                foreach (var unkPrefix in orderedUnkPrefixes)
                {
                    if (unkPrefix.Value == 1)
                        continue;

                    Console.WriteLine(unkPrefix.Key + ": " + unkPrefix.Value);
                }
            }
        }

        private static bool overrideCheck(bool overrideName, uint fdid, bool forceOverride, string incomingName = "")
        {
            // if there's a name already in the lookup, and it's not the same as the incoming name, we should override it to keep model names consistent
            if (!string.IsNullOrEmpty(incomingName))
                if (Namer.IDToNameLookup.TryGetValue((int)fdid, out var existingName))
                    if (!existingName.Equals(incomingName, StringComparison.OrdinalIgnoreCase))
                        return true;

            return fdid != 0 && (forceOverride || overrideName || Namer.NeedsName((int)fdid));
        }

        public struct M2Model
        {
            public uint version;

            public uint physFileID;
            public uint skelFileID;

            public uint[] boneFileDataIDs;
            public uint[] skinFileDataIDs;
            public uint[] lod_skinFileDataIDs;
            public AFID[] animFileDataIDs;
            public uint[] textureFileDataIDs;
            public uint[] recursiveParticleModelFileIDs;
            public uint[] geometryParticleModelFileIDs;

            public string name;
            public uint nViews;
            public Event[] events;

            public short[] textureCombos;
            public uint[] texturesWithFlags;
            public uint[] particleTextures;

        }
        public struct AFID
        {
            public short animID;
            public short subAnimID;
            public uint fileDataID;
        }

        public struct Event
        {
            public string identifier;
            public uint data;
            public uint bone;
            public float position_x;
            public float position_y;
            public float position_z;
            public ushort interpolationType;
            public ushort GlobalSequence;
            public uint nTimestampEntries;
            public uint ofsTimestampList;
        }

        private static M2Model ParseM2(MemoryStream ms)
        {
            var model = new M2Model();
            var m3ChunkNames = new List<uint>() {
'M' << 0 | '3' << 8 | 'D' << 16 | 'T' << 24,  // "M3DT"
'M' << 0 | '3' << 8 | 'S' << 16 | 'I' << 24,  // "M3SI"
'M' << 0 | '3' << 8 | 'S' << 16 | 'T' << 24,  // "M3ST"
'M' << 0 | 'E' << 8 | 'S' << 16 | '3' << 24,  // "MES3"
'M' << 0 | '3' << 8 | 'C' << 16 | 'L' << 24,  // "M3CL"
'M' << 0 | '3' << 8 | 'S' << 16 | 'V' << 24,  // "M3SV"
'M' << 0 | '3' << 8 | 'X' << 16 | 'F' << 24   // "M3XF"
};

            using (var bin = new BinaryReader(ms))
            {
                while (bin.BaseStream.Position < bin.BaseStream.Length)
                {
                    var chunkName = bin.ReadUInt32();

                    if (m3ChunkNames.Contains(chunkName))
                    {
                        // This is a M3 file, not M2
                        throw new Exception("M3 files are not supported yet!");
                    }

                    var chunkSize = bin.ReadUInt32();

                    if (chunkName == 0)
                        throw new Exception("M2 is encrypted");

                    var prevPos = bin.BaseStream.Position;
                    switch (chunkName)
                    {
                        case 'M' << 0 | 'D' << 8 | '2' << 16 | '1' << 24:
                            using (Stream m2stream = new ReadOnlyMemoryStream(bin.ReadBytes((int)chunkSize)))
                            {
                                model = ParseYeOldeM2Struct(m2stream);
                            }

                            bin.BaseStream.Position = prevPos += chunkSize;

                            break;
                        case 'A' << 0 | 'F' << 8 | 'I' << 16 | 'D' << 24: // Animation file IDs
                            var afids = new AFID[chunkSize / 8];
                            for (var a = 0; a < chunkSize / 8; a++)
                            {
                                afids[a].animID = bin.ReadInt16();
                                afids[a].subAnimID = bin.ReadInt16();
                                afids[a].fileDataID = bin.ReadUInt32();
                            }
                            model.animFileDataIDs = afids;
                            break;
                        case 'B' << 0 | 'F' << 8 | 'I' << 16 | 'D' << 24: // Bone file IDs
                            var bfids = new uint[chunkSize / 4];
                            for (var b = 0; b < chunkSize / 4; b++)
                            {
                                bfids[b] = bin.ReadUInt32();
                            }
                            model.boneFileDataIDs = bfids;
                            break;
                        case 'S' << 0 | 'F' << 8 | 'I' << 16 | 'D' << 24: // Skin file IDs
                            var nEntries = chunkSize / 4;
                            var sfids = new uint[nEntries];
                            for (var s = 0; s < nEntries; s++)
                            {
                                sfids[s] = bin.ReadUInt32();
                            }
                            model.skinFileDataIDs = sfids;
                            break;
                        case 'P' << 0 | 'F' << 8 | 'I' << 16 | 'D' << 24: // Phys file ID
                            model.physFileID = bin.ReadUInt32();
                            break;
                        case 'S' << 0 | 'K' << 8 | 'I' << 16 | 'D' << 24: // Skel file ID
                            model.skelFileID = bin.ReadUInt32();
                            break;
                        case 'T' << 0 | 'X' << 8 | 'I' << 16 | 'D' << 24: // Texture file IDs
                            var txids = new uint[chunkSize / 4];
                            for (var t = 0; t < chunkSize / 4; t++)
                            {
                                txids[t] = bin.ReadUInt32();
                            }
                            model.textureFileDataIDs = txids;
                            break;
                        case 'R' << 0 | 'P' << 8 | 'I' << 16 | 'D' << 24: // Recursive particle file IDs
                            var rpids = new uint[chunkSize / 4];
                            for (var t = 0; t < chunkSize / 4; t++)
                            {
                                rpids[t] = bin.ReadUInt32();
                            }
                            model.recursiveParticleModelFileIDs = rpids;
                            break;
                        case 'G' << 0 | 'P' << 8 | 'I' << 16 | 'D' << 24: // Geometry particle file IDs
                            var gpids = new uint[chunkSize / 4];
                            for (var t = 0; t < chunkSize / 4; t++)
                            {
                                gpids[t] = bin.ReadUInt32();
                            }
                            model.geometryParticleModelFileIDs = gpids;
                            break;
                        default:
                            bin.BaseStream.Position += chunkSize;
                            break;
                    }
                }
            }

            return model;
        }

        private static M2Model ParseYeOldeM2Struct(Stream m2stream)
        {
            var model = new M2Model();

            var textureCombos = new List<short>();
            var particleTextures = new List<uint>();

            using (var bin = new BinaryReader(m2stream, System.Text.Encoding.ASCII, true))
            {
                var startPos = bin.BaseStream.Position;

                var header = bin.ReadUInt32();
                if (header != ('M' << 0 | 'D' << 8 | '2' << 16 | '0' << 24))
                {
                    throw new Exception("Invalid M2 file!");
                }

                model.version = bin.ReadUInt32();
                var lenModelname = bin.ReadUInt32();
                var ofsModelname = bin.ReadUInt32();

                bin.BaseStream.Position = startPos + 0x044;

                model.nViews = bin.ReadUInt32();

                bin.BaseStream.Position = startPos + 0x50;

                var nTextures = bin.ReadUInt32();
                var ofsTextures = bin.ReadUInt32();

                bin.BaseStream.Position = startPos + 0x80;

                var nTextureCombos = bin.ReadUInt32();
                var ofsTextureCombos = bin.ReadUInt32();

                bin.BaseStream.Position = startPos + ofsTextureCombos;
                for (var i = 0; i < nTextureCombos; i++)
                    textureCombos.Add(bin.ReadInt16());

                model.textureCombos = textureCombos.ToArray();

                bin.BaseStream.Position = startPos + 0x100;

                var nEvents = bin.ReadUInt32();
                var ofsEvents = bin.ReadUInt32();

                bin.BaseStream.Position = startPos + 0x128;

                var nParticles = bin.ReadUInt32();
                var ofsParticles = bin.ReadUInt32();

                bin.BaseStream.Position = ofsParticles + 8;
                for (var i = 0; i < nParticles; i++)
                {
                    bin.ReadBytes(22); // Skip to the texture refs
                    var textureID = bin.ReadInt16();
                    // 5 bits per texture id
                    var tex1 = (textureID >> 10) & 0x1F;
                    var tex2 = (textureID >> 5) & 0x1F;
                    var tex3 = textureID & 0x1F;
                    particleTextures.Add((uint)tex1);
                    particleTextures.Add((uint)tex2);
                    particleTextures.Add((uint)tex3);
                    bin.ReadBytes(468);
                }

                model.particleTextures = particleTextures.ToArray();

                if (lenModelname != 0)
                {
                    bin.BaseStream.Position = ofsModelname;
                    model.name = new string(bin.ReadChars((int)lenModelname));
                    model.name = model.name.Remove(model.name.Length - 1); //remove last char, empty
                }

                model.events = ReadEvents(nEvents, ofsEvents, bin);

                bin.BaseStream.Position = ofsTextures;
                var texturesWithFlags = new List<uint>();
                for (var i = 0; i < nTextures; i++)
                {
                    var type = bin.ReadUInt32();
                    var flags = bin.ReadUInt32();
                    if (flags != 0)
                        texturesWithFlags.Add((uint)i);

                    var lenFilename = bin.ReadUInt32();
                    var ofsFilename = bin.ReadUInt32();
                }

                model.texturesWithFlags = texturesWithFlags.ToArray();
            }

            return model;
        }

        private static Event[] ReadEvents(uint nEvents, uint ofsEvents, BinaryReader bin)
        {
            bin.BaseStream.Position = ofsEvents;
            var events = new Event[nEvents];
            for (var i = 0; i < nEvents; i++)
            {
                events[i] = new Event()
                {
                    identifier = System.Text.Encoding.ASCII.GetString(bin.ReadBytes(4)),
                    data = bin.ReadUInt32(),
                    bone = bin.ReadUInt32(),
                    position_x = bin.ReadSingle(),
                    position_y = bin.ReadSingle(),
                    position_z = bin.ReadSingle(),
                    interpolationType = bin.ReadUInt16(),
                    GlobalSequence = bin.ReadUInt16(),
                    nTimestampEntries = bin.ReadUInt32(),
                    ofsTimestampList = bin.ReadUInt32()
                };
            }
            return events;
        }
    }
}
