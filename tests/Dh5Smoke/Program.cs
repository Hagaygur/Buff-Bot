using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class Program
{
    private const string ExpectedPluginId = "2b33003c-5e26-40b2-9097-b14c2e7c66ca";
    private const string ExpectedPluginName = "Buff Bot";
    private const string ExpectedAuthor = "Warned";
    private const string ExpectedAssemblyName = "VoK.BuffBot";
    private const string ExpectedUpdateSource = "https://github.com/Hagaygur/Buff-Bot/releases/latest/download/plugin.metadata";

    // DDO PropertyIDs verified end-to-end
    private const uint WeenieNamePropertyId = 0x0000011Cu;
    private const uint EffectNamePropertyId = 0x1000048Du;
    private const uint EffectIsHarmfulPropertyId = 0x10000A49u;
    private const uint DeathLifeStatePropertyId = 0x10000E0Cu;
    private const uint DeathSoulStoneIdPropertyId = 0x10001868u;
    private const uint EffectIsGuildBuffPropertyId = 0x1000B046u;
    private const uint SpellMasterPropertyId = 0x100011CBu;
    private const uint UsageActionDidPropertyId = 0x10001AE9u;
    private const uint EnhancementCellFeatPropertyId = 0x10005CFDu;
    private const uint ActionNameStringInfoPropertyId = 0x10001A56u;
    private const uint ActionTargetTypePropertyId = 0x10001A4Cu;
    private const uint ActionIsActivePropertyId = 0x10001AE6u;
    private const uint ActionIsHarmfulPropertyId = 0x1000275Cu;
    private const uint ActionSpCostPropertyId = 0x10003BE4u;
    private const uint ActionCooldownTimer1PropertyId = 0x10001DCAu;
    private const uint ActionCooldownTimer2PropertyId = 0x10001DC6u;
    private const uint ActionCooldownTimer3PropertyId = 0x10001DC7u;
    private const uint ActionCooldownDuration1PropertyId = 0x10001DCBu;
    private const uint FeatActivationCounterNamePropertyId = 0x10002253u;
    private const uint GrantedFeatArrayPropertyId = 0x10001510u;
    private const uint GrantedFeatPropertyId = 0x10001516u;
    private const uint SpellGlobalCooldownTimerPropId = 0x10001DCEu;
    private const uint ActionGlobalCooldownTimerPropId = 0x10001DCFu;
    private const uint SpellCastStagePropId = 0x10000B7Bu;
    private const uint ActionCurrentEffectStagePropId = 0x10001A79u;
    private const uint FeatMetamagicExtendPropId = 0x1000203Du;
    private const uint SpellMetamagicFlagsPropId = 0x1000204Cu;
    private const uint FeatMetamagicFlagsPropId = 0x1000204Du;
    private const uint ExtendSpellFeatDid = 0x70002EDEu;

    private static int _passedCount;

    private static void Pass(string message)
    {
        _passedCount++;
        Console.WriteLine($"PASS [{_passedCount:00}] {message}");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception($"ASSERTION FAILED: {message}");
    }

    // Official DH 5 Issuer public keys (DungeonHelper.Common.Trust.IssuerKeys.All) for standalone verification.
    private static readonly string[] Dh5IssuerPublicKeyPems =
    [
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA/NSKszqyT4VuQ2Wqdv7m
        a/3uzuiWAksb4a4YdGpGY51ERz/nLq6/d9OkPSWgd/EFtuAbrthlTMacX4LvBgW1
        tjMgUnzoa/rV1kz1uYF/vUXGwmaQIdlcGwJ3etM509/0y0PrMYmy4bN6OGo2sFdl
        ERtzKOKIun3c9duqYfSyTCeWZycKPLNbHsMO2eCPc50Gt2clN7h4Tl8kseT9I0cw
        7nNJBtAPOKhAG9CeiPCM6nDaK/h3CVhTy/ATZpScwbI1B8PoU5NwTs2rciM/AHSI
        x98US3nO0A5/rFValMn1WAYEme0PGe9UGY06B1fc9H36c4BmSIvGhmbURLLn2dqI
        0Iv8BpKpqo0rARi2x+8JbIgp46DutuL7GBfluLTGRmAAT+qujlLSgmb2BS95iaxU
        /E6JGpIBtxFsLAJBq1EEuVECz6s6pYwtU4X0Xc+0/SkOB9K959P9ggjx+oTvkzYY
        +pZct8QJ29z36TEkJo2pRNMT5KATrKU//rVvHm68rmmVztp58RcVFVJBe0MjQE85
        WimZMhzimOCpBi8Pe145n9nV3EOeC5wRzX0EE19bEYhpIBOkQnXkw8pp+NJaQmRi
        g+btOCM2BnMlJGvb4zqtqwNfBFrYp75iDNOcF9KY4qYh1OuBZ6i2sckQ4zFpdwda
        Mh0xljf1LIvwH0E14M/zXCcCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA7NRxqo5aL2dvgiA8EHO7
        ebwFWFmng3XxwkKyDqROB23bQZ8fB+MQgp83r5GRQ+wMG+BAXzfIsVnbXRbQu2xr
        Of0jph3f7VYk/bUIXqumCRgQvpKMNkzTFG8tST3kodIib0oL/RyLxbxZHULy7rLx
        NXMpKPaDprLMdPX4yab3pXVUuG6+Ku10BmJ5ZpEYpTRJdlX3cqWv113BBKh/cmqU
        KEh31Td5bJSTopnTu54I5Yblihr47DgqXCg67krz4v1DxmsZjdU7eREBNvu8u7RE
        HZ7D6FHNXUtAPwVIqUZwrk09rPggWFBjP0/kyY/OcfjEEGRCaPKPFpEit0N+4eRe
        wzXP5cJfZnQMN9JBA0QSqx8jx46MbYRgQAHHxgEYtoGWECG6+bLDPR5rYyuy8vR6
        m2E8S5h9e7NPdA8s0wpo2r4lG25aHzTD2i99gwYpBaiqzXeBMZMz3GEGn8Lfx1fZ
        l+jjKKXrbLPrPhhxi6WgIx7TpeVllReLF8aK1lVWhF+e35VB4lBnFbfTCJXjdtdE
        JQCmESR3yOuCCrckPtyutIZDpTJJEAb5X2cgazDOYiyClZR7xa9BhP1Qtr/rmPFc
        inkikyNrtgzP6hRgD9EsvNmXhrQoSsXJV9oQxhpleCVbDB6E5ZZWc/THZHTm0jjf
        XfR9M5d/QeDiu0A75hOwG/cCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEArHeOe3w5hbuuW2uJUDXx
        8ks9q7GeWRqW56+C84TS8CUFrS7YkI9LUmkyl5ezb6CqWOVmZuuus+X+loKJb6z6
        EPs/19g7Kyoxhhnt0YJ5UOfBiPW9xcR0hUYs7zS3JncFqayHs67QZAvxPg7Qu3QK
        X5w8dWYXvGDYyYc7q0+QKid4AuS3ihGKpIJGBn/gpYcZR8+yLQ+iTP3gZrzeTjuM
        BrFMWCB4NazkBl6Q6b5HyhxDhJTVONfDcLfKg/Vw/Rz9x6Xh22D8rCfyvfR8jlDk
        4VcXS3U25PaYrRBkD6Ucju8LUiO32sZJSXLGhn7BMoRG34nDvrMVlUGyHfAbUQpD
        zHG4+E7tip7Bkq9bHuJvmfFJBrPx+0qrml8ZFlEOuLCuRDJIcgmXa+BznBWgyFLl
        vkJYzrmqExQcySN4ckbXHEeiv/3SpTIqGVWuG/hqhdYdYQvwPv8XY8aGzbAs/8kM
        Evq7Ey3jioSqRB+WakesXeC8TpFM5sNbQxtS3aLo7ScZhNj4Npl2UEzs7tibczmZ
        5UqSUTDH9Qx1cLvVD7LN2DuN7knibwaH42rHU/jfOfg/ZjTRFNqhxvwqDOEI0ynb
        tK1cCjiotJVzuLbIYQFn742Q7KAU96UqQ1ziFYXCpZYBxX2xOeu/6G33VU2M9216
        tnVLJz9H+7Bva0hYkDNjDMMCAwEAAQ==
        -----END PUBLIC KEY-----
        """,
        """
        -----BEGIN PUBLIC KEY-----
        MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEAsxBADWLHQH/j38K79WFi
        3HQlyU73gF9iM433UewsK3zoRXMpsRg83n4Ts34TtTne/MobuCWpK78imw/DEZF8
        RZD8zBwe2uTg7whqBST/fX1xc8xofv4NwxXvMm4DivnNsZq1Zk3GiBGxxKjIqntk
        Fw1U1ekpFOdBBuGi+UousOqVDdObAcKdDX1srCUqXOV3uYKNx2btSbVUfXY4Yaha
        Ynnct/aEGWlLQushMfrWx5vihY/150KI36k9RV4SeTdfsfANnAOrn5k/jTUpRMNi
        zyaTCz7LyyaPbeDAOQxCEz/ZL6Csszc4nClvqOaOejKuMlSJ2xbfj0U3GKb8EcRt
        sLC4/XmHcaZ/5i7H02NvGXPribBI/bb7sYssoYpyYuk/Pp4+J8NxiRqjbUCfdGOU
        jUUnnIFQQdiOpu23X2Mp2Dy7DT8e65+tB043k2tTKwbHfHk18vCfTbN+rDjBIPEu
        YurlaAgje3CN4EJrIXt6nE+skeStkVkB7GSbYUbiyZP6hITtPfVUR3LoMLO4NUYx
        tBgvQ13bTdL2J8kMove79BOPZTii9qfzfbmoiM2y6G+QEvHgZylVjrQQ1pwehSbt
        Mw0wrVxFKUO8FFvd2xz4VrzsuRRMXTvSSNGTAHnZIhY1DeWcdXv4HpCwkvPLQoLE
        rftxfNSLLIyzuHvQ1DFmxxECAwEAAQ==
        -----END PUBLIC KEY-----
        """
    ];

    // DH 5 PluginLoader security scanner rules
    private static readonly HashSet<string> ForbiddenDh5PInvokes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ReadProcessMemory", "WriteProcessMemory", "OpenProcess", "VirtualAllocEx",
        "VirtualProtectEx", "CreateRemoteThread", "NtReadVirtualMemory", "NtWriteVirtualMemory",
        "SetWindowsHookExA", "SetWindowsHookExW", "LoadLibraryA", "LoadLibraryW",
        "LoadLibraryExA", "LoadLibraryExW", "GetProcAddress"
    };

    private static readonly HashSet<string> ForbiddenDh5TypeRefs = new(StringComparer.Ordinal)
    {
        "System.Runtime.Loader.AssemblyLoadContext",
        "System.Runtime.InteropServices.NativeLibrary",
        "System.Reflection.Emit.DynamicMethod",
        "System.Reflection.Emit.ILGenerator",
        "System.Reflection.Emit.AssemblyBuilder",
        "System.Reflection.Emit.MethodBuilder",
        "System.Reflection.Emit.TypeBuilder"
    };

    private static readonly HashSet<string> ForbiddenDh5MemberRefs = new(StringComparer.Ordinal)
    {
        "System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer",
        "System.Reflection.Assembly.Load",
        "System.Reflection.Assembly.LoadFile",
        "System.Reflection.Assembly.LoadFrom",
        "System.Reflection.Assembly.UnsafeLoadFrom"
    };

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: Dh5Smoke <dh5-plugin-zip-or-dll> <dh5-sdk-dir> [--require-signed]");
            return 2;
        }

        string targetPath = Path.GetFullPath(args[0]);
        string sdkDir = Path.GetFullPath(args[1]);
        bool requireSigned = args.Any(a => a.Equals("--require-signed", StringComparison.OrdinalIgnoreCase));
        string sdkDllPath = Path.Combine(sdkDir, "VoK.Sdk.dll");
        if (!File.Exists(sdkDllPath))
            throw new FileNotFoundException("VoK.Sdk.dll not found in DH 5 SDK directory.", sdkDllPath);

        string tempWork = Path.Combine(Path.GetTempPath(), "bb-dh5-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempWork);

        try
        {
            string dllPath;
            string[] assembliesToScan;
            if (targetPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                dllPath = VerifyAndExtractZip(targetPath, tempWork, requireSigned, Dh5IssuerPublicKeyPems, verifyAuthenticode: true);
                assembliesToScan = Directory.GetFiles(tempWork, "*.dll", SearchOption.AllDirectories)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            else
            {
                if (requireSigned)
                    throw new Exception("--require-signed requires a packaged DH 5 plugin .zip archive");
                dllPath = targetPath;
                assembliesToScan = [dllPath];
                Pass($"Direct DLL smoke target: {Path.GetFileName(dllPath)} (unsigned mode)");
            }

            VerifyPeReferencesAndTokens(dllPath, sdkDllPath, assembliesToScan);
            RunEphemeralSignedBundleRoundTrip(dllPath, tempWork);
            await RunFunctionalRuntimeSmokeAsync(dllPath, sdkDllPath, tempWork);

            Console.WriteLine($"ALL {_passedCount} DH 5 SMOKE CHECKS PASSED.");
            return 0;
        }
        finally
        {
            try { Directory.Delete(tempWork, true); } catch { }
        }
    }

    // =========================================================================
    // 1. Canonical ZIP & Cryptographic 8-File Trust-Gate Verification
    // =========================================================================

    private static string VerifyAndExtractZip(
        string zipPath,
        string extractDir,
        bool requireSigned,
        string[] issuerPems,
        bool verifyAuthenticode)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries.Select(e => e.FullName).ToList();

        foreach (string name in entries)
        {
            if (name.Contains('\\') || name.StartsWith("./", StringComparison.Ordinal) || name.StartsWith("/", StringComparison.Ordinal))
                throw new Exception($"Non-canonical archive entry path: '{name}'");
            if (name.Contains('/'))
                throw new Exception($"DH 5 plugin ZIP must place files at archive root (no folder prefix): '{name}'");
            string lower = name.ToLowerInvariant();
            if (lower is "vok.sdk.dll" || lower.EndsWith(".pdb", StringComparison.Ordinal) || lower.EndsWith(".key", StringComparison.Ordinal) || lower.EndsWith(".pfx", StringComparison.Ordinal))
                throw new Exception($"Forbidden file in DH 5 plugin ZIP: '{name}'");
        }

        foreach (var entry in archive.Entries)
        {
            string dest = Path.Combine(extractDir, entry.FullName);
            entry.ExtractToFile(dest, overwrite: true);
        }

        string metaPath = Path.Combine(extractDir, "plugin.metadata");
        if (!File.Exists(metaPath))
            throw new Exception("Missing plugin.metadata at archive root");

        using (var metaDoc = JsonDocument.Parse(File.ReadAllText(metaPath)))
        {
            var root = metaDoc.RootElement;
            string pluginName = root.GetProperty("PluginName").GetString() ?? "";
            string curVer = root.GetProperty("CurrentVersion").GetString() ?? "";
            string updateSource = root.TryGetProperty("UpdateSource", out var updateProp) ? (updateProp.GetString() ?? "") : "";
            if (pluginName != ExpectedPluginName)
                throw new Exception($"plugin.metadata PluginName mismatch: expected '{ExpectedPluginName}', got '{pluginName}'");
            if (string.IsNullOrWhiteSpace(curVer))
                throw new Exception("plugin.metadata CurrentVersion is empty");
            if (updateSource != ExpectedUpdateSource)
                throw new Exception($"plugin.metadata UpdateSource mismatch: expected '{ExpectedUpdateSource}', got '{updateSource}'");
            bool allowedHasCurrent = root.GetProperty("AllowedVersions").EnumerateArray()
                .Any(v => v.GetProperty("Version").GetString() == curVer);
            if (!allowedHasCurrent)
                throw new Exception($"plugin.metadata AllowedVersions does not include CurrentVersion '{curVer}'");
        }

        string dllPath = Path.Combine(extractDir, ExpectedAssemblyName + ".dll");
        if (!File.Exists(dllPath) || !File.Exists(Path.Combine(extractDir, ExpectedAssemblyName + ".deps.json")))
            throw new Exception($"Missing {ExpectedAssemblyName}.dll or {ExpectedAssemblyName}.deps.json at archive root");

        string manifestPath = Path.Combine(extractDir, ExpectedPluginName + ".manifest");
        bool isSigned = File.Exists(manifestPath);
        if (requireSigned && !isSigned)
            throw new Exception("Expected signed DH 5 bundle (--require-signed), but manifest is missing");

        if (isSigned)
        {
            var expected8 = new[]
            {
                $"{ExpectedPluginName}.entitlement",
                $"{ExpectedPluginName}.entitlement.sig",
                $"{ExpectedPluginName}.manifest",
                $"{ExpectedPluginName}.manifest.sig",
                $"{ExpectedPluginName}.pem",
                $"{ExpectedAssemblyName}.deps.json",
                $"{ExpectedAssemblyName}.dll",
                "plugin.metadata"
            };
            var actualSorted = entries.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            var expectedSorted = expected8.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (!actualSorted.SequenceEqual(expectedSorted))
                throw new Exception($"Signed DH 5 ZIP entries mismatch.\nExpected: {string.Join(", ", expectedSorted)}\nActual  : {string.Join(", ", actualSorted)}");

            VerifyCryptographicTrustGate(extractDir, dllPath, issuerPems, verifyAuthenticode);
        }

        return dllPath;
    }

    private static void VerifyCryptographicTrustGate(string dir, string dllPath, string[] issuerPems, bool verifyAuthenticode)
    {
        byte[] entBytes = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.entitlement"));
        byte[] entSig = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.entitlement.sig"));
        byte[] manifestBytes = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.manifest"));
        byte[] manifestSig = File.ReadAllBytes(Path.Combine(dir, $"{ExpectedPluginName}.manifest.sig"));
        string pemText = File.ReadAllText(Path.Combine(dir, $"{ExpectedPluginName}.pem"));

        bool issuerVerified = false;
        foreach (string issuerPem in issuerPems)
        {
            using var issuerRsa = RSA.Create();
            issuerRsa.ImportFromPem(issuerPem);
            if (issuerRsa.VerifyData(entBytes, entSig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                issuerVerified = true;
                break;
            }
        }
        if (!issuerVerified)
            throw new Exception("Entitlement signature failed verification against issuer public keys");

        string expectedFp;
        using (var entDoc = JsonDocument.Parse(entBytes))
        {
            var root = entDoc.RootElement;
            if (!string.Equals(root.GetProperty("pluginId").GetString(), ExpectedPluginId, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Entitlement pluginId mismatch");
            if (root.GetProperty("pluginName").GetString() != ExpectedPluginName)
                throw new Exception("Entitlement pluginName mismatch");
            if (root.GetProperty("authorName").GetString() != ExpectedAuthor)
                throw new Exception("Entitlement authorName mismatch");
            expectedFp = (root.GetProperty("authorKeyFingerprint").GetString() ?? "").Trim().ToUpperInvariant();
        }

        using var authorRsa = RSA.Create();
        authorRsa.ImportFromPem(pemText);
        string actualPemFp = Convert.ToHexString(SHA256.HashData(authorRsa.ExportSubjectPublicKeyInfo()));
        if (!string.Equals(actualPemFp, expectedFp, StringComparison.OrdinalIgnoreCase))
            throw new Exception($".pem SPKI SHA-256 '{actualPemFp}' != entitlement authorKeyFingerprint '{expectedFp}'");

        if (!authorRsa.VerifyData(manifestBytes, manifestSig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new Exception("Manifest RSA-SHA256 signature failed verification against author .pem");

        var manifestMap = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var manDoc = JsonDocument.Parse(manifestBytes))
        {
            var root = manDoc.RootElement;
            if (root.GetProperty("formatVersion").GetInt32() != 1)
                throw new Exception("Manifest formatVersion must be 1");
            if (root.GetProperty("pluginName").GetString() != ExpectedPluginName)
                throw new Exception("Manifest pluginName mismatch");
            foreach (var item in root.GetProperty("entries").EnumerateArray())
            {
                string path = item.GetProperty("path").GetString()!;
                string sha = item.GetProperty("sha256").GetString()!.ToUpperInvariant();
                manifestMap[path] = sha;
            }
        }

        var diskFiles = Directory.GetFiles(dir)
            .Select(Path.GetFileName)
            .Where(n => n is not null && n != $"{ExpectedPluginName}.manifest" && n != $"{ExpectedPluginName}.manifest.sig")
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal);

        if (!diskFiles.SetEquals(manifestMap.Keys))
            throw new Exception("Manifest entry set mismatch against extracted files");

        foreach (var (rel, expectedSha) in manifestMap)
        {
            string actualSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dir, rel))));
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Manifest SHA-256 mismatch for '{rel}'");
        }

        if (verifyAuthenticode && OperatingSystem.IsWindows())
        {
            VerifyWindowsAuthenticode(dllPath, expectedFp);
        }
    }

    private static void RunEphemeralSignedBundleRoundTrip(string dllPath, string tempWork)
    {
        string stageDir = Path.Combine(tempWork, "ephemeral-stage");
        string extractDir = Path.Combine(tempWork, "ephemeral-extract");
        string zipPath = Path.Combine(tempWork, "BuffBot-ephemeral-signed.zip");
        Directory.CreateDirectory(stageDir);
        Directory.CreateDirectory(extractDir);

        using var issuerRsa = RSA.Create(2048);
        using var authorRsa = RSA.Create(2048);
        string issuerPubPem = issuerRsa.ExportSubjectPublicKeyInfoPem();
        string authorPubPem = authorRsa.ExportSubjectPublicKeyInfoPem();
        string authorFp = Convert.ToHexString(SHA256.HashData(authorRsa.ExportSubjectPublicKeyInfo()));

        // Copy DLL & deps.json (or synthesize minimal deps.json if absent next to DLL)
        File.Copy(dllPath, Path.Combine(stageDir, $"{ExpectedAssemblyName}.dll"), overwrite: true);
        string srcDeps = Path.Combine(Path.GetDirectoryName(dllPath)!, $"{ExpectedAssemblyName}.deps.json");
        string dstDeps = Path.Combine(stageDir, $"{ExpectedAssemblyName}.deps.json");
        if (File.Exists(srcDeps))
            File.Copy(srcDeps, dstDeps, overwrite: true);
        else
            File.WriteAllText(dstDeps, "{\"runtimeTarget\":{\"name\":\".NETCoreApp,Version=v10.0\"},\"targets\":{},\"libraries\":{}}", Encoding.UTF8);

        // plugin.metadata
        string metadataJson = JsonSerializer.Serialize(new
        {
            PluginName = ExpectedPluginName,
            UpdateSource = ExpectedUpdateSource,
            CurrentVersion = "1.0.0",
            AllowedVersions = new[] { new { Version = "1.0.0" } }
        });
        File.WriteAllText(Path.Combine(stageDir, "plugin.metadata"), metadataJson, Encoding.UTF8);

        // Author .pem
        File.WriteAllText(Path.Combine(stageDir, $"{ExpectedPluginName}.pem"), authorPubPem, Encoding.UTF8);

        // Entitlement + Issuer RSA-SHA256 signature
        byte[] entBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            pluginId = ExpectedPluginId,
            pluginName = ExpectedPluginName,
            authorName = ExpectedAuthor,
            authorKeyFingerprint = authorFp
        }));
        byte[] entSig = issuerRsa.SignData(entBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        File.WriteAllBytes(Path.Combine(stageDir, $"{ExpectedPluginName}.entitlement"), entBytes);
        File.WriteAllBytes(Path.Combine(stageDir, $"{ExpectedPluginName}.entitlement.sig"), entSig);

        // Manifest covering all 6 non-manifest files + Author RSA-SHA256 signature
        var manifestEntries = Directory.GetFiles(stageDir)
            .Select(p => Path.GetFileName(p)!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(name => new
            {
                path = name,
                sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(stageDir, name))))
            })
            .ToArray();

        byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            pluginName = ExpectedPluginName,
            entries = manifestEntries
        }));
        byte[] manifestSig = authorRsa.SignData(manifestBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        File.WriteAllBytes(Path.Combine(stageDir, $"{ExpectedPluginName}.manifest"), manifestBytes);
        File.WriteAllBytes(Path.Combine(stageDir, $"{ExpectedPluginName}.manifest.sig"), manifestSig);

        // Create canonical root-only 8-file ZIP
        using (var fs = File.Create(zipPath))
        using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (string file in Directory.GetFiles(stageDir).OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(file)!;
                var entry = za.CreateEntry(name, CompressionLevel.Optimal);
                using var input = File.OpenRead(file);
                using var output = entry.Open();
                input.CopyTo(output);
            }
        }

        // Verify round-trip extraction + trust gate
        string extractedDll = VerifyAndExtractZip(zipPath, extractDir, requireSigned: true, [issuerPubPem], verifyAuthenticode: false);
        Assert(File.Exists(extractedDll), "Extracted DLL exists after ephemeral signed round-trip");

        // Negative tamper check: flip 1 byte in deps.json and verify trust gate rejects it
        string depsFile = Path.Combine(extractDir, $"{ExpectedAssemblyName}.deps.json");
        byte[] tampered = File.ReadAllBytes(depsFile);
        tampered[0] ^= 0x01;
        File.WriteAllBytes(depsFile, tampered);

        bool tamperRejected = false;
        try
        {
            VerifyCryptographicTrustGate(extractDir, extractedDll, [issuerPubPem], verifyAuthenticode: false);
        }
        catch
        {
            tamperRejected = true;
        }
        Assert(tamperRejected, "Tampered manifest file must fail cryptographic trust-gate verification");

        Pass("Ephemeral RSA test-issuer 8-file signed entitlement/manifest round-trip + tamper rejection");
    }

    private static void VerifyWindowsAuthenticode(string dllPath, string expectedSpkiFp)
    {
        byte[] pkcs7;
        using (var fs = File.OpenRead(dllPath))
        using (var pe = new PEReader(fs))
        {
            var dir = pe.PEHeaders.PEHeader?.CertificateTableDirectory ?? default;
            if (dir.RelativeVirtualAddress <= 0 || dir.Size <= 8)
                throw new Exception($"DLL '{dllPath}' does not contain a PE Authenticode certificate table");
            fs.Position = dir.RelativeVirtualAddress;
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            int dwLength = br.ReadInt32();
            _ = br.ReadUInt16();
            ushort wCertType = br.ReadUInt16();
            if (wCertType != 0x0002 || dwLength <= 8)
                throw new Exception($"Unexpected WIN_CERTIFICATE type 0x{wCertType:X4}");
            pkcs7 = br.ReadBytes(dwLength - 8);
        }

        var root = new AsnReader(pkcs7, AsnEncodingRules.BER).ReadSequence();
        _ = root.ReadObjectIdentifier();
        var signedData = root.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();
        _ = signedData.ReadInteger();
        _ = signedData.ReadSetOf();
        _ = signedData.ReadSequence();
        var certsSet = signedData.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 0));
        bool matchedSigner = false;
        while (certsSet.HasData)
        {
            ReadOnlyMemory<byte> certDer = certsSet.ReadEncodedValue();
            using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(certDer.Span);
            using RSA? certRsa = cert.GetRSAPublicKey();
            if (certRsa is null) continue;
            string certFp = Convert.ToHexString(SHA256.HashData(certRsa.ExportSubjectPublicKeyInfo()));
            if (string.Equals(certFp, expectedSpkiFp, StringComparison.OrdinalIgnoreCase))
            {
                matchedSigner = true;
                break;
            }
        }
        if (!matchedSigner)
            throw new Exception("Authenticode PKCS#7 signer cert SPKI did not match authorKeyFingerprint");

        int trustStatus = WinVerifyTrustFile(dllPath);
        const int TrustESubjectNotTrusted = unchecked((int)0x800B0004);
        const int CertEUntrustedRoot = unchecked((int)0x800B0109);
        const int CertEChaining = unchecked((int)0x800B010A);
        if (trustStatus != 0 && trustStatus != CertEUntrustedRoot && trustStatus != CertEChaining && trustStatus != TrustESubjectNotTrusted)
            throw new Exception($"WinVerifyTrust failed with HRESULT 0x{trustStatus:X8}");
    }

    // =========================================================================
    // 2. PE Metadata, Security Constraints & Isolated ALC Token Resolution
    // =========================================================================

    private static void VerifyPeReferencesAndTokens(string dllPath, string sdkDllPath, string[] assembliesToScan)
    {
        var forbiddenRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Windows.Forms",
            "System.Media",
            "System.Windows.Extensions",
            "System.Drawing.Common"
        };

        var typeRefTokens = new List<int>();
        var memberRefTokens = new List<int>();
        var scannedAssemblies = new List<string>();

        foreach (string candidatePath in assembliesToScan)
        {
            using var fs = File.OpenRead(candidatePath);
            using var pe = new PEReader(fs);
            bool isMainPlugin = string.Equals(Path.GetFullPath(candidatePath), Path.GetFullPath(dllPath), StringComparison.OrdinalIgnoreCase);
            if (!pe.HasMetadata)
            {
                if (isMainPlugin)
                    throw new Exception($"Main DH 5 plugin assembly has no managed metadata: '{candidatePath}'");
                continue;
            }

            MetadataReader mr = pe.GetMetadataReader();
            VerifyDh5SecurityConstraints(mr);
            scannedAssemblies.Add(Path.GetFileName(candidatePath));

            if (isMainPlugin)
            {
                foreach (AssemblyReferenceHandle handle in mr.AssemblyReferences)
                {
                    string refName = mr.GetString(mr.GetAssemblyReference(handle).Name);
                    if (forbiddenRefs.Contains(refName))
                        throw new Exception($"Forbidden DH 4 desktop assembly reference in DH 5 plugin: '{refName}'");
                }

                foreach (TypeReferenceHandle tr in mr.TypeReferences)
                    typeRefTokens.Add(MetadataTokens.GetToken(tr));

                foreach (MemberReferenceHandle mem in mr.MemberReferences)
                    memberRefTokens.Add(MetadataTokens.GetToken(mem));
            }
        }

        Assert(scannedAssemblies.Count > 0, "At least one managed assembly scanned");
        Pass($"DH 5 security constraints (0 unsafe, 0/15 forbidden P/Invokes, 0/7 forbidden TypeRefs, 0/5 forbidden MemberRefs) on {string.Join(", ", scannedAssemblies)}");

        var alc = new IsolatedPluginAlc(sdkDllPath);
        try
        {
            Assembly asm = alc.LoadFromAssemblyPath(dllPath);
            Module mod = asm.ManifestModule;

            int resolvedTypes = 0;
            foreach (int token in typeRefTokens)
            {
                _ = mod.ResolveType(token) ?? throw new Exception($"Unresolved TypeRef token 0x{token:X8}");
                resolvedTypes++;
            }

            int resolvedMembers = 0;
            Type[] structArgs = [typeof(int), typeof(int), typeof(int), typeof(int)];
            Type[] refArgs = [typeof(string), typeof(string), typeof(string), typeof(string)];
            foreach (int token in memberRefTokens)
            {
                MemberInfo? resolved;
                try
                {
                    resolved = mod.ResolveMember(token);
                }
                catch (ArgumentException ex) when (ex.Message.Contains("generic context", StringComparison.OrdinalIgnoreCase))
                {
                    try { resolved = mod.ResolveMember(token, structArgs, structArgs); }
                    catch (ArgumentException) { resolved = mod.ResolveMember(token, refArgs, refArgs); }
                }
                if (resolved is null)
                    throw new Exception($"Unresolved MemberRef token 0x{token:X8}");
                resolvedMembers++;
            }

            Pass($"Isolated ALC PE inspection: 0 WinForms/System.Media refs, {resolvedTypes} TypeRefs + {resolvedMembers} MemberRefs resolved (0 unresolved)");
        }
        finally
        {
            alc.Unload();
        }
    }

    private static void VerifyDh5SecurityConstraints(MetadataReader mr)
    {
        var violations = new List<string>();

        foreach (CustomAttributeHandle cah in mr.CustomAttributes)
        {
            CustomAttribute ca = mr.GetCustomAttribute(cah);
            string? attrTypeName = ResolveCustomAttributeTypeName(mr, ca.Constructor);
            if (string.Equals(attrTypeName, "System.Security.UnverifiableCodeAttribute", StringComparison.Ordinal))
                violations.Add("Rule 1 (UnverifiableCodeAttribute / unsafe code)");
        }

        foreach (MethodDefinitionHandle mh in mr.MethodDefinitions)
        {
            MethodDefinition md = mr.GetMethodDefinition(mh);
            MethodImport import = md.GetImport();
            bool isPInvoke = (md.Attributes & MethodAttributes.PinvokeImpl) != 0 || !import.Name.IsNil;
            if (!isPInvoke) continue;

            string methodName = mr.GetString(md.Name);
            string importName = import.Name.IsNil ? "" : mr.GetString(import.Name);
            if (ForbiddenDh5PInvokes.Contains(methodName))
                violations.Add($"Rule 2 (forbidden P/Invoke MethodDefinition): {methodName}");
            if (!string.IsNullOrEmpty(importName) && ForbiddenDh5PInvokes.Contains(importName))
                violations.Add($"Rule 2 (forbidden P/Invoke MethodImport): {importName}");
        }

        foreach (TypeReferenceHandle trh in mr.TypeReferences)
        {
            string? fullName = GetFullTypeName(mr, trh);
            if (!string.IsNullOrEmpty(fullName) && ForbiddenDh5TypeRefs.Contains(fullName))
                violations.Add($"Rule 3 (forbidden TypeReference): {fullName}");
        }

        foreach (MemberReferenceHandle mrh in mr.MemberReferences)
        {
            MemberReference mref = mr.GetMemberReference(mrh);
            string? parentType = GetFullTypeName(mr, mref.Parent);
            if (string.IsNullOrEmpty(parentType)) continue;
            string memberFullName = $"{parentType}.{mr.GetString(mref.Name)}";
            if (ForbiddenDh5MemberRefs.Contains(memberFullName))
                violations.Add($"Rule 4 (forbidden MemberReference): {memberFullName}");
        }

        if (violations.Count > 0)
            throw new Exception("DH 5 security violation(s):\n - " + string.Join("\n - ", violations));
    }

    private static string? ResolveCustomAttributeTypeName(MetadataReader mr, EntityHandle ctorHandle) => ctorHandle.Kind switch
    {
        HandleKind.MemberReference => GetFullTypeName(mr, mr.GetMemberReference((MemberReferenceHandle)ctorHandle).Parent),
        HandleKind.MethodDefinition => GetFullTypeName(mr, mr.GetMethodDefinition((MethodDefinitionHandle)ctorHandle).GetDeclaringType()),
        _ => null
    };

    private static string? GetFullTypeName(MetadataReader mr, EntityHandle handle)
    {
        if (handle.IsNil) return null;
        if (handle.Kind == HandleKind.TypeReference)
        {
            TypeReference tr = mr.GetTypeReference((TypeReferenceHandle)handle);
            string name = mr.GetString(tr.Name);
            if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                string? decl = GetFullTypeName(mr, tr.ResolutionScope);
                return string.IsNullOrEmpty(decl) ? name : $"{decl}+{name}";
            }
            string ns = mr.GetString(tr.Namespace);
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }
        if (handle.Kind == HandleKind.TypeDefinition)
        {
            TypeDefinition td = mr.GetTypeDefinition((TypeDefinitionHandle)handle);
            string name = mr.GetString(td.Name);
            TypeDefinitionHandle declHandle = td.GetDeclaringType();
            if (!declHandle.IsNil)
            {
                string? decl = GetFullTypeName(mr, declHandle);
                return string.IsNullOrEmpty(decl) ? name : $"{decl}+{name}";
            }
            string ns = mr.GetString(td.Namespace);
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }
        return null;
    }

    // =========================================================================
    // 3. End-to-End Mocked VoK.Sdk 5.3.0.0 Runtime Tests
    // =========================================================================

    private static async Task RunFunctionalRuntimeSmokeAsync(string dllPath, string sdkDllPath, string tempWork)
    {
        var alc = new IsolatedPluginAlc(sdkDllPath, isCollectible: false);
        Assembly sdk = alc.LoadFromAssemblyPath(sdkDllPath);
        Assembly pluginAsm = alc.LoadFromAssemblyPath(dllPath);

        // --- A. Plugin Attributes, 36x36 PNG via AssemblyExtensions.GetResourceBytes, WindowVisible ---
        string? company = pluginAsm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        Assert(company == ExpectedAuthor, $"Expected [AssemblyCompany(\"{ExpectedAuthor}\")], got '{company}'");

        Type iPluginType = sdk.GetType("VoK.Sdk.IPlugin")!;
        Type pluginIdAttrType = sdk.GetType("VoK.Sdk.PluginIdAttribute")!;
        Type pluginNameAttrType = sdk.GetType("VoK.Sdk.PluginNameAttribute")!;
        Type pluginIconAttrType = sdk.GetType("VoK.Sdk.PluginIconAttribute")!;
        Type asmExtType = sdk.GetType("VoK.Sdk.AssemblyExtensions")!;

        Type pluginType = pluginAsm.GetTypes().Single(t => t.IsPublic && !t.IsAbstract && iPluginType.IsAssignableFrom(t));

        Guid actualId = (Guid)pluginIdAttrType.GetProperty("Id")!.GetValue(pluginType.GetCustomAttribute(pluginIdAttrType)!)!;
        string actualName = (string)pluginNameAttrType.GetProperty("Name")!.GetValue(pluginType.GetCustomAttribute(pluginNameAttrType)!)!;
        string iconResSuffix = (string)pluginIconAttrType.GetProperty("ResourceName")!.GetValue(pluginType.GetCustomAttribute(pluginIconAttrType)!)!;

        Assert(actualId == new Guid(ExpectedPluginId), $"PluginId mismatch: {actualId}");
        Assert(actualName == ExpectedPluginName, $"PluginName mismatch: {actualName}");
        Assert(iconResSuffix == "Icon.png", $"PluginIcon mismatch: {iconResSuffix}");

        string iconResName = pluginAsm.GetManifestResourceNames()
            .Single(n => n.EndsWith(iconResSuffix, StringComparison.OrdinalIgnoreCase));
        MethodInfo getResBytes = asmExtType.GetMethod("GetResourceBytes", BindingFlags.Static | BindingFlags.Public)!;
        byte[] iconBytes = (byte[])getResBytes.Invoke(null, [pluginAsm, iconResName])!;
        Assert(iconBytes.Length >= 24 && iconBytes[0] == 0x89 && iconBytes[1] == 0x50 && iconBytes[2] == 0x4E && iconBytes[3] == 0x47,
            "Embedded icon is not a valid PNG via AssemblyExtensions.GetResourceBytes");
        int pngW = (iconBytes[16] << 24) | (iconBytes[17] << 16) | (iconBytes[18] << 8) | iconBytes[19];
        int pngH = (iconBytes[20] << 24) | (iconBytes[21] << 16) | (iconBytes[22] << 8) | iconBytes[23];
        Assert(pngW == 36 && pngH == 36, $"Expected 36x36 PNG icon, got {pngW}x{pngH}");
        Pass($"Plugin attributes ([PluginId], [PluginName], [PluginIcon]) + 36x36 PNG verified via AssemblyExtensions.GetResourceBytes ({iconBytes.Length} bytes)");

        // --- B. Zero-jitter 0.000 px TabularMetrics verification ---
        Type tabType = pluginAsm.GetType("VoK.BuffBot.TabularMetrics")!;
        MethodInfo layoutMethod = tabType.GetMethod("LayoutCountdownSlot", BindingFlags.Static | BindingFlags.Public)!;
        string[] transitions = ["999.9s", "59:59", "10:00", "59.9s", "10.0s", "0.1s", "PERM", "MISS"];
        double? expectedSlotW = null;
        foreach (string txt in transitions)
        {
            object layout = layoutMethod.Invoke(null, [txt, 8.4, 4.6])!;
            double w = (double)layout.GetType().GetProperty("SlotWidthPx")!.GetValue(layout)!;
            expectedSlotW ??= w;
            Assert(Math.Abs(w - expectedSlotW.Value) < 1e-9, $"Tabular slot width drifted on '{txt}': {w} vs {expectedSlotW.Value}");
        }
        Pass($"0.000 px zero-jitter tabular layout verified across {transitions.Length} transitions (slotWidth={expectedSlotW:0.0}px)");

        // --- C. Instantiate plugin with mocked VoK.Sdk 5.3.0.0 harness ---
        string settingsFolder = Path.Combine(tempWork, "plugin-settings");
        var mock = new MockDh5Host(sdk);
        object plugin = Activator.CreateInstance(pluginType)!;

        // Verify ToolbarImage == null & WindowVisible real get/set
        PropertyInfo visProp = iPluginType.GetProperty("WindowVisible")!;
        PropertyInfo tbProp = iPluginType.GetProperty("ToolbarImage")!;
        Assert(tbProp.GetValue(plugin) is null, "ToolbarImage must be null");
        Assert((bool)visProp.GetValue(plugin)! == false, "WindowVisible must default to false");
        visProp.SetValue(plugin, true);
        Assert((bool)visProp.GetValue(plugin)! == true, "WindowVisible must persist true");
        visProp.SetValue(plugin, false);
        Assert((bool)visProp.GetValue(plugin)! == false, "WindowVisible must persist false");

        iPluginType.GetMethod("Initialize")!.Invoke(plugin, [mock.DataProxy, mock.EventProxy, settingsFolder]);
        iPluginType.GetMethod("ClientFrameStep")!.Invoke(plugin, null);

        object engine = pluginType.GetProperty("Engine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugin)!;
        Type engineType = engine.GetType();
        Type settingsType = pluginAsm.GetType("VoK.BuffBot.Settings")!;
        Type buffDefType = pluginAsm.GetType("VoK.BuffBot.BuffDefinition")!;
        Type buffCatType = pluginAsm.GetType("VoK.BuffBot.BuffCategory")!;
        Type buffExtendType = pluginAsm.GetType("VoK.BuffBot.BuffExtendMode")!;
        MethodInfo tickOnce = engineType.GetMethod("TickOnceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo evalNow = engineType.GetMethod("EvaluateNow", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo readSettings = engineType.GetMethod("ReadSettingsSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo saveSettings = engineType.GetMethod("SaveSettings", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo getHud = engineType.GetMethod("GetHudSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo castNext = engineType.GetMethod("CastNextBuff", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo resolveMeta = engineType.GetMethod("ResolveActionMetadata", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo scanActive = engineType.GetMethod("ScanActiveBuffsSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo scanBuild = engineType.GetMethod("ScanBuildAbilitiesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo filterBuild = engineType.GetMethod("FilterBuildAbilities", BindingFlags.Static | BindingFlags.NonPublic)!;
        PropertyInfo clockOffsetProp = engineType.GetProperty("ClockOffsetSeconds", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo captureProp = engineType.GetProperty("HotkeyCaptureActive", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo sessionEpochProp = engineType.GetProperty("SessionEpoch", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo activeCharKeyProp = engineType.GetProperty("ActiveCharacterKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo metaCacheCountProp = engineType.GetProperty("ActionMetaCacheCount", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Pass("Dh5Plugin lifecycle (Initialize, ToolbarImage=null, real WindowVisible, non-blocking ClientFrameStep)");

        // --- D. Weenie Chain (Spell_Master 0x100011CB) + Negative-Cache Poisoning Guard ---
        const uint outerDeathWardDid = 0x70010001u;
        const uint spellMasterDeathWardDid = 0x70010002u;
        const uint timerPropDeathWard = 0x10009101u;
        const uint chargePropDisplacement = 0x10009102u;
        const uint neverSeenChargeProp = 0x10009199u;
        const uint displacementActionDid = 0x70010010u;
        const uint hasteActionDid = 0x70010020u;
        const uint prepActionDid = 0x70010030u;

        // First query missing DID -> must NOT be negative-cached!
        const uint transientMissingDid = 0x70099999u;
        object missingMeta1 = resolveMeta.Invoke(engine, [transientMissingDid])!;
        Assert((string)missingMeta1.GetType().GetProperty("Name")!.GetValue(missingMeta1)! == "", "Missing weenie returns blank name");
        Assert((int)metaCacheCountProp.GetValue(engine)! == 0, "Missing hop0 weenie must NOT poison _actionMetaCache");

        mock.WeenieProps[transientMissingDid] = new MockWeenieProps { Name = "Recovered Buff", IsActive = true };
        object recoveredMeta = resolveMeta.Invoke(engine, [transientMissingDid])!;
        Assert((string)recoveredMeta.GetType().GetProperty("Name")!.GetValue(recoveredMeta)! == "Recovered Buff", "Subsequent lookup resolves after .dat loads");

        // Configure Spell_Master chain for Death Ward: outer selector -> 0x100011CB Spell_Master
        mock.WeenieProps[outerDeathWardDid] = new MockWeenieProps
        {
            SpellMasterDid = spellMasterDeathWardDid
        };
        mock.WeenieProps[spellMasterDeathWardDid] = new MockWeenieProps
        {
            Name = "Death Ward",
            CooldownTimer1 = timerPropDeathWard,
            CooldownDuration1 = 12.0,
            SpCost = 25,
            TargetType = 0x03, // Friend | Self (real DDO bitmask 0x1 | 0x2)
            IsActive = true
        };
        mock.WeenieProps[displacementActionDid] = new MockWeenieProps
        {
            Name = "Displacement",
            ChargePropId = chargePropDisplacement,
            SpCost = 20,
            TargetType = 0x02, // Self
            IsActive = true
        };
        mock.WeenieProps[hasteActionDid] = new MockWeenieProps
        {
            Name = "Haste",
            ChargePropId = neverSeenChargeProp,
            SpCost = 15,
            TargetType = 0x03, // Friend | Self
            IsActive = true
        };
        mock.WeenieProps[prepActionDid] = new MockWeenieProps
        {
            Name = "Tenser's Transformation",
            SpCost = 35,
            TargetType = 0x02, // Self
            IsActive = true
        };

        object dwMeta = resolveMeta.Invoke(engine, [outerDeathWardDid])!;
        Assert((uint)dwMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(dwMeta)! == outerDeathWardDid,
            "Spell_Master (0x100011CB) must NOT overwrite outer castable selector ResolvedActionDid");
        Assert((string)dwMeta.GetType().GetProperty("Name")!.GetValue(dwMeta)! == "Death Ward", "Spell_Master supplies buff Name");
        uint[] dwTimers = (uint[])dwMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(dwMeta)!;
        Assert(dwTimers.Contains(timerPropDeathWard), "Spell_Master supplies 0x10001DCA cooldown timer PropertyID");
        Pass("Weenie 4-hop chain (Spell_Master 0x100011CB preserves outer ActionDid) + negative-cache guard");

        // --- E. Configure Character & Watched Buffs, then Test Wave 1 Concurrency + Wave 2 Single Hydration ---
        mock.ServerName = "Khyber";
        mock.CharacterId = 0x10000001UL;
        mock.EntityName = ""; // Blank on entity so Wave 2 launches GetCurrentCharacterNameAsync concurrently!
        mock.FallbackCharacterName = "Ori";
        mock.SelfSpellPoints = 1500;
        mock.ServerTimestamp = 5000.0;
        mock.InTown = false;
        mock.LifeState = 4; // Alive
        mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 0, ShortcutType = 1, ReferenceDid = outerDeathWardDid });
        mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 1, ShortcutType = 1, ReferenceDid = displacementActionDid });
        mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 2, ShortcutType = 18, ReferenceDid = 0x99990001u, ItemIid = 0 }); // Weapon set (excluded!)

        object MakeBuff(string id, string name, int cat, int bar, int slot, uint actionDid, int[]? effDids = null, int extendMode = 0)
        {
            object catEnum = Enum.ToObject(buffCatType, cat);
            object extEnum = Enum.ToObject(buffExtendType, extendMode);
            return Activator.CreateInstance(buffDefType, [id, name, catEnum, bar, slot, actionDid, effDids, 0.0, 0.0, true, 0.0, extEnum])!;
        }

        // First tick loads Ori's profile; then save buffs onto Ori's profile
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert((string?)activeCharKeyProp.GetValue(engine) == "Khyber_Ori", $"Expected character key Khyber_Ori, got '{activeCharKeyProp.GetValue(engine)}'");

        object s0 = readSettings.Invoke(engine, null)!;
        Array buffArr = Array.CreateInstance(buffDefType, 4);
        buffArr.SetValue(MakeBuff("death-ward", "Death Ward", 0, 1, 1, 0u), 0); // Essential, Bar 1 Slot 1
        buffArr.SetValue(MakeBuff("displacement", "Displacement", 0, 1, 2, 0u), 1); // Essential, Bar 1 Slot 2
        buffArr.SetValue(MakeBuff("haste", "Haste", 1, 0, 0, hasteActionDid), 2); // Optional, Direct Action
        buffArr.SetValue(MakeBuff("tensers", "Tenser's Transformation", 2, 0, 0, prepActionDid), 3); // PreFight, Direct Action
        // Verify v1.1.2 defaults: GlobalCooldownFloorSeconds == 0.0 and CastAnimationDelaySeconds == 0.0
        Assert(Math.Abs((double)settingsType.GetProperty("GlobalCooldownFloorSeconds")!.GetValue(s0)!) < 1e-9,
            "v1.1.2 DefaultGlobalCooldownFloorSeconds must be 0.0");
        Assert(Math.Abs((double)settingsType.GetProperty("CastAnimationDelaySeconds")!.GetValue(s0)!) < 1e-9,
            "v1.1.2 DefaultCastAnimationDelaySeconds must be 0.0");
        // Set explicit animation/GCD floor for Section F single-tap gate check (then reset after)
        settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(s0, 1.25);
        settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(s0, 1.0);
        settingsType.GetProperty("Buffs")!.SetValue(s0, buffArr);
        saveSettings.Invoke(engine, [s0]);

        // Test Wave 1 Concurrency using a barrier: InTownAsync and GetCurrentCharacterAsync must BOTH start before either completes!
        mock.EnableWave1Barrier = true;
        mock.EntityName = "";
        mock.HydrationHistory.Clear();
        mock.CharacterNameAsyncCalls = 0;
        await (Task)tickOnce.Invoke(engine, null)!;
        mock.EnableWave1Barrier = false;

        Assert(mock.Wave1BothStartedConcurrently, "Wave 1 must launch InTownAsync and GetCurrentCharacterAsync concurrently via Task.WhenAll");
        Assert(mock.HydrationHistory.Count == 1, $"Wave 2 must perform a single UpdateProperties call (saw {mock.HydrationHistory.Count})");
        uint[] hydrated = mock.HydrationHistory[0];
        Assert(hydrated.Contains(DeathLifeStatePropertyId), "Wave 2 must hydrate 0x10000E0C (Death_LifeState)");
        Assert(hydrated.Contains(DeathSoulStoneIdPropertyId), "Wave 2 must hydrate 0x10001868 (Death_SoulStoneId)");
        Assert(hydrated.Contains(SpellGlobalCooldownTimerPropId), "Wave 2 must hydrate 0x10001DCE (Spell GCD)");
        Assert(hydrated.Contains(ActionGlobalCooldownTimerPropId), "Wave 2 must hydrate 0x10001DCF (Action GCD)");
        Assert(hydrated.Contains(SpellCastStagePropId), "Wave 2 must hydrate 0x10000B7B (Spell_CastStage)");
        Assert(hydrated.Contains(ActionCurrentEffectStagePropId), "Wave 2 must hydrate 0x10001A79 (Action_CurrentEffectStage)");
        Assert(hydrated.Contains(FeatMetamagicExtendPropId), "Wave 2 must hydrate 0x1000203D (Feat_Metamagic_Extend)");
        Assert(hydrated.Contains(timerPropDeathWard), "Wave 2 must hydrate configured buff cooldown timer 0x10001DCA ref");
        Assert(hydrated.Contains(chargePropDisplacement), "Wave 2 must hydrate configured buff charge counter 0x10002253 ref");
        Assert(mock.CharacterNameAsyncCalls >= 1, "Wave 2 must launch GetCurrentCharacterNameAsync when entity.Name is blank");
        Pass("Batched 2-Wave async scan: Wave 1 concurrency barrier + Wave 2 single UpdateProperties (LifeState, SoulStone, 0x10001DCE/F, 0x10000B7B, 0x10001A79, 0x10001DCA, 0x10002253)");

        // --- F. Simultaneous Multi-Buff Expiry Queue, Hotbar Null-Target Retry, 2.2s Grace Advance & Interrupt Re-Queue ---
        object snap1 = getHud.Invoke(engine, null)!;
        Array q1 = (Array)snap1.GetType().GetProperty("Queue")!.GetValue(snap1)!;
        Assert(q1.Length == 3, $"Expected 3 queued buffs (2 Core + 1 Opt, PreFight unarmed silent), got {q1.Length}");
        Assert(GetQueueItemBuffId(q1.GetValue(0)!) == "death-ward", "Queue #1 must be Core Death Ward");
        Assert(GetQueueItemBuffId(q1.GetValue(1)!) == "displacement", "Queue #2 must be Core Displacement");
        Assert(GetQueueItemBuffId(q1.GetValue(2)!) == "haste", "Queue #3 must be Optional Haste");

        // Targeted InvokeHotbar(0, 0, selfId) returns false -> must immediately retry InvokeHotbar(0, 0, null)
        mock.FailTargetedHotbarForSlot0 = true;
        mock.HotbarInvokes.Clear();
        object castRes1 = castNext.Invoke(engine, [null, false])!;
        Assert((bool)castRes1.GetType().GetField("Item1")!.GetValue(castRes1)!, "Cast #1 must succeed via null-target hotbar fallback");
        Assert(mock.HotbarInvokes.Count == 2
            && mock.HotbarInvokes[0] == (0u, 0u, mock.CharacterId)
            && mock.HotbarInvokes[1] == (0u, 0u, (ulong?)null),
            "Hotbar mode must try InvokeHotbar(bar-1, slot-1, selfId) then retry InvokeHotbar(bar-1, slot-1, null) on false");
        mock.FailTargetedHotbarForSlot0 = false;

        // Immediately after cast #1, Death Ward is in 2.2s PendingCast grace -> primary actionable advances to #2 (Displacement)!
        object snapAfter1 = getHud.Invoke(engine, null)!;
        object primaryAfter1 = snapAfter1.GetType().GetProperty("PrimaryItem")!.GetValue(snapAfter1)!;
        Assert(GetQueueItemBuffId(primaryAfter1) == "displacement", "2.2s pending-cast grace must advance primary from #1 to #2 (Displacement)");

        // Immediate single-tap Cast #2 is blocked by RespectGlobalCooldownOnSingleCast (1.25s anim / 1.0s GCD)!
        object castBlockedGcd = castNext.Invoke(engine, [null, false])!;
        Assert(!(bool)castBlockedGcd.GetType().GetField("Item1")!.GetValue(castBlockedGcd)!,
            "Immediate single-tap Cast #2 must wait on GCD/animation when RespectGlobalCooldownOnSingleCast=true");
        string blockedMsg = (string)castBlockedGcd.GetType().GetField("Item2")!.GetValue(castBlockedGcd)!;
        Assert(blockedMsg.StartsWith("Waiting on ", StringComparison.Ordinal), $"Expected 'Waiting on ...', got '{blockedMsg}'");

        // Advance clock to +1.4s (past 1.25s anim & 1.0s GCD, still inside 2.2s PendingCast grace!) -> Cast #2 succeeds!
        clockOffsetProp.SetValue(engine, 1.4);
        object castRes2 = castNext.Invoke(engine, [null, false])!;
        Assert((bool)castRes2.GetType().GetField("Item1")!.GetValue(castRes2)!, "Cast #2 (Displacement) must succeed once animation/GCD clears");
        Assert(mock.HotbarInvokes.Last() == (0u, 1u, mock.CharacterId), "Cast #2 must invoke Bar 1 Slot 2");

        // Interrupt simulation (Bug #5): advance clock just past 2.2s grace (2.8s < 12.0s speculative KnownCooldownSeconds)
        // without Death Ward landing -> speculative CD clears and Death Ward immediately re-queues as Missing & Ready!
        clockOffsetProp.SetValue(engine, 2.8);
        evalNow.Invoke(engine, null);
        object snapAfterInterrupt = getHud.Invoke(engine, null)!;
        object primaryAfterInterrupt = snapAfterInterrupt.GetType().GetProperty("PrimaryItem")!.GetValue(snapAfterInterrupt)!;
        Assert(GetQueueItemBuffId(primaryAfterInterrupt) == "death-ward", "Interrupted cast must re-queue Death Ward right after 2.2s grace");
        Assert(GetQueueItemReadinessName(primaryAfterInterrupt) == "Ready",
            $"Interrupted Death Ward must be Ready (not locked out by 12s speculative CD), got '{GetQueueItemReadinessName(primaryAfterInterrupt)}'");
        Pass("Simultaneous multi-buff queue, InvokeHotbar null-target retry, 2.2s grace advance #1->#2, and interrupt re-queue (speculative CD cleared)");

        // --- G. Server Cooldown (IDoubleProperty vs GetServerTimestamp) & 0x10002253 0-Charge Skip-to-Ready ---
        // Advance past Displacement's 2.2s pending-cast grace (cast at t=1.4 -> expires at t=3.6)
        clockOffsetProp.SetValue(engine, 4.0);
        // Observe Displacement charges positive (2) first, then drop to 0 so observed-positive triggers NoCharges.
        mock.EntityDoubleProps[timerPropDeathWard] = mock.ServerTimestamp + 15.0; // Death Ward on server CD
        mock.EntityInt32Props[chargePropDisplacement] = 2; // Positive charge observation
        await (Task)tickOnce.Invoke(engine, null)!;

        // Now drop Displacement charges to 0 (neverSeenChargeProp on Haste remains absent -> must NOT false-positive!)
        mock.EntityInt32Props[chargePropDisplacement] = 0;
        await (Task)tickOnce.Invoke(engine, null)!;

        object snapSkip = getHud.Invoke(engine, null)!;
        object primarySkip = snapSkip.GetType().GetProperty("PrimaryItem")!.GetValue(snapSkip)!;
        Assert(GetQueueItemBuffId(primarySkip) == "haste",
            $"Server CD on #1 + 0 charges on #2 must skip to ready #3 (Haste), got '{GetQueueItemBuffId(primarySkip)}'");
        Assert(GetQueueItemReadinessName(GetQueueItemById(snapSkip, "death-ward")) == "OnCooldown", "Death Ward must be OnCooldown");
        Assert(GetQueueItemReadinessName(GetQueueItemById(snapSkip, "displacement")) == "NoCharges", "Displacement must be NoCharges");
        Assert(GetQueueItemReadinessName(primarySkip) == "Ready", "Haste with never-seen absent charge prop must remain Ready");

        // Cast Haste via direct ActionDid
        mock.ActionInvokes.Clear();
        object castHaste = castNext.Invoke(engine, [null, false])!;
        Assert((bool)castHaste.GetType().GetField("Item1")!.GetValue(castHaste)!, "Direct ActionDid cast of Haste must succeed");
        Assert(mock.ActionInvokes.Contains((hasteActionDid, mock.CharacterId)), "Haste must invoke InvokeAction(hasteActionDid, selfId)");
        Pass("Server CD (IDoubleProperty vs GetServerTimestamp), 0x10002253 0-charge skip-to-ready, and absent-charge guard");

        // Clear CD/charges for next tests
        mock.EntityDoubleProps.Clear();
        mock.EntityInt32Props[chargePropDisplacement] = 3;

        // --- H. PreFight Silent When Unarmed & Active When Armed ---
        clockOffsetProp.SetValue(engine, 6.0);
        mock.ActiveEffects.Clear();
        mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Duration = 300f, Expiration = DateTime.UtcNow.AddMinutes(5) };
        mock.ActiveEffects[102] = new MockActiveEffect { EffectId = 102, EffectDid = 0x55000002, Name = "Displacement", Duration = 180f, Expiration = DateTime.UtcNow.AddMinutes(3) };
        mock.ActiveEffects[103] = new MockActiveEffect { EffectId = 103, EffectDid = 0x55000003, Name = "Haste", Duration = 120f, Expiration = DateTime.UtcNow.AddMinutes(2) };
        await mock.RaiseEffectExpressAsync(101, 0x55000001, 300f, "Death Ward");
        await mock.RaiseEffectExpressAsync(102, 0x55000002, 180f, "Displacement");
        await mock.RaiseEffectExpressAsync(103, 0x55000003, 120f, "Haste");
        await (Task)tickOnce.Invoke(engine, null)!;

        object snapUnarmedDefault = getHud.Invoke(engine, null)!;
        Assert((bool)snapUnarmedDefault.GetType().GetProperty("Visible")!.GetValue(snapUnarmedDefault)!,
            "With default AutoHideWhenAllActive=false, HUD stays calmly visible showing closest-to-refresh buff");
        Assert(((Array)snapUnarmedDefault.GetType().GetProperty("Queue")!.GetValue(snapUnarmedDefault)!).Length == 0, "PreFight must stay silent when unarmed");

        await mock.InvokeChatCommandAsync("bb", "hud autohide on");
        object snapUnarmed = getHud.Invoke(engine, null)!;
        Assert(!(bool)snapUnarmed.GetType().GetProperty("Visible")!.GetValue(snapUnarmed)!, "HUD must auto-hide when /bb hud autohide on and all Core/Opt active");
        Assert(((Array)snapUnarmed.GetType().GetProperty("Queue")!.GetValue(snapUnarmed)!).Length == 0, "PreFight must stay silent when unarmed");

        await mock.InvokeChatCommandAsync("bb", "prep");
        object snapArmed = getHud.Invoke(engine, null)!;
        Assert((bool)snapArmed.GetType().GetProperty("PreFightArmed")!.GetValue(snapArmed)!, "/bb prep must arm PreFight");
        Assert((bool)snapArmed.GetType().GetProperty("Visible")!.GetValue(snapArmed)!, "HUD must become visible when armed with missing PreFight buff");
        Assert(GetQueueItemBuffId(snapArmed.GetType().GetProperty("PrimaryItem")!.GetValue(snapArmed)!) == "tensers", "Primary must be Tenser's Transformation when PreFight armed");

        mock.ActionInvokes.Clear();
        await mock.InvokeChatCommandAsync("bb", "cast");
        Assert(mock.ActionInvokes.Contains((prepActionDid, mock.CharacterId)), "/bb cast must cast armed PreFight buff");
        await mock.InvokeChatCommandAsync("bb", "hud autohide off");
        Pass("PreFight silent when unarmed (calm ambient default + /bb hud autohide on/off), active & castable when armed via /bb prep");

        // --- I. On-Cast EffectDid Learning + OnEffectDialog (EffectSpellDid) + Guild Buff 0x1000B046 Filtering ---
        // Cast Tenser's just happened (within 3.0s learning window).
        // First fire a Guild Ship Buff (0x1000B046 = true) -> MUST be rejected from learning!
        const int guildEffectDid = 0x77009999;
        const int tensersEffectDid = 0x77001234;
        mock.WeenieProps[unchecked((uint)guildEffectDid)] = new MockWeenieProps { Name = "Tenser's Transformation", IsGuildBuff = true };
        mock.WeenieProps[unchecked((uint)tensersEffectDid)] = new MockWeenieProps { Name = "Tenser's Transformation", IsGuildBuff = false };

        await mock.RaiseEffectExpressAsync(201, guildEffectDid, duration: 3600f);
        object settingsAfterGuild = readSettings.Invoke(engine, null)!;
        int[] tensersDidsAfterGuild = GetBuffEffectDids(settingsAfterGuild, "tensers");
        Assert(!tensersDidsAfterGuild.Contains(guildEffectDid), "Guild buff (0x1000B046) must NOT be auto-learned");

        // Now fire OnEffectDialog (with EffectSpellDid) + OnEffectExpress for real beneficial buff -> MUST learn!
        await mock.RaiseEffectDialogAsync(202, tensersEffectDid, unchecked((int)prepActionDid), duration: 120f);
        await mock.RaiseEffectExpressAsync(202, tensersEffectDid, duration: 120f);
        object settingsAfterLearn = readSettings.Invoke(engine, null)!;
        int[] tensersDidsAfterLearn = GetBuffEffectDids(settingsAfterLearn, "tensers");
        Assert(tensersDidsAfterLearn.Contains(tensersEffectDid), "Beneficial non-guild EffectDid must be auto-learned on cast");

        // Verify ScanActiveBuffsSnapshot flags guild buff, matches hotbar cast source by normalized name,
        // and EXCLUDES harmful debuffs flagged via 0x10000A49 (Effect_IsHarmful) from both capture & matcher (Bug #2)!
        const int debuffEffectDid = 0x7000048B; // Real DDO 'Slow' Effect_IsHarmful == 1
        mock.WeenieProps[unchecked((uint)debuffEffectDid)] = new MockWeenieProps
        {
            EffectName = "Slow",
            EffectIsHarmful = true // 0x10000A49 == 1 (Action_IsHarmful 0x1000275C is NOT set)
        };
        mock.ActiveEffects[201] = new MockActiveEffect { EffectId = 201, EffectDid = guildEffectDid, Name = "Chronoscope", IsGuildBuff = true, Expiration = DateTime.UtcNow.AddMinutes(60) };
        mock.ActiveEffects[205] = new MockActiveEffect { EffectId = 205, EffectDid = debuffEffectDid, Name = "", Expiration = DateTime.UtcNow.AddSeconds(30) };
        await mock.RaiseEffectExpressAsync(205, debuffEffectDid, 30f);
        await (Task)tickOnce.Invoke(engine, null)!;

        Array activeCandidates = (Array)scanActive.Invoke(engine, null)!;
        bool sawGuild = false;
        bool sawDeathWardHotbarMatch = false;
        bool sawHarmfulDebuff = false;
        foreach (object cand in activeCandidates)
        {
            int did = (int)cand.GetType().GetProperty("EffectDid")!.GetValue(cand)!;
            bool isGuild = (bool)cand.GetType().GetProperty("IsGuildBuff")!.GetValue(cand)!;
            int bar = (int)cand.GetType().GetProperty("MatchedHotbar")!.GetValue(cand)!;
            int slot = (int)cand.GetType().GetProperty("MatchedSlot")!.GetValue(cand)!;
            if (did == guildEffectDid && isGuild) sawGuild = true;
            if (did == 0x55000001 && bar == 1 && slot == 1) sawDeathWardHotbarMatch = true;
            if (did == debuffEffectDid) sawHarmfulDebuff = true;
        }
        Assert(sawGuild, "ScanActiveBuffsSnapshot must flag 0x1000B046 guild buff");
        Assert(sawDeathWardHotbarMatch, "ScanActiveBuffsSnapshot must auto-match hotbar cast source by normalized name");
        Assert(!sawHarmfulDebuff, "0x10000A49 Effect_IsHarmful==1 debuff must be excluded from Active Buffs capture");

        // Also verify a 0x10000A49==1 debuff with the same name as a watched buff ("Death Ward") does NOT match in BuffEffectMatcher!
        const int harmfulFakeDwDid = 0x7000F48B;
        mock.WeenieProps[unchecked((uint)harmfulFakeDwDid)] = new MockWeenieProps
        {
            EffectName = "Death Ward",
            EffectIsHarmful = true
        };
        mock.ActiveEffects.Remove(101); // Remove real Death Ward
        await mock.RaiseEffectSuppressAsync(101);
        mock.ActiveEffects[206] = new MockActiveEffect { EffectId = 206, EffectDid = harmfulFakeDwDid, Name = "", Expiration = DateTime.UtcNow.AddSeconds(30) };
        await mock.RaiseEffectExpressAsync(206, harmfulFakeDwDid, 30f);
        await (Task)tickOnce.Invoke(engine, null)!;
        object snapWithHarmfulDw = getHud.Invoke(engine, null)!;
        Assert(GetQueueItemById(snapWithHarmfulDw, "death-ward") is not null,
            "0x10000A49 Effect_IsHarmful==1 debuff must NOT satisfy watched Death Ward buff");
        mock.ActiveEffects.Remove(205);
        mock.ActiveEffects.Remove(206);
        await mock.RaiseEffectSuppressAsync(205);
        await mock.RaiseEffectSuppressAsync(206);
        mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Expiration = DateTime.UtcNow.AddMinutes(5) };
        await mock.RaiseEffectExpressAsync(101, 0x55000001, 300f, "Death Ward");
        await (Task)tickOnce.Invoke(engine, null)!;
        Pass("On-cast EffectDid learning, OnEffectDialog SpellDid capture, guild buff 0x1000B046, and 0x10000A49 Effect_IsHarmful filtering");

        // --- J. 4-Source Build Scan + 250-Skill Search Filter ---
        // Populate 250+ spells/enhancements/feats (including harmful/foe-only skills)
        mock.PreparedSpells.Clear();
        mock.KnownSpells.Clear();
        mock.Enhancements.Clear();
        mock.DestinyTrees.Clear();
        mock.ReaperTrees.Clear();
        mock.CharacterFeatDids.Clear();

        for (uint i = 0; i < 180; i++)
        {
            uint did = 0x71000000u + i;
            bool harmful = i % 5 == 0;
            // Real DDO TargetType bitmasks (0x10001A4C IBitFieldProperty):
            // 0x03 = Friend | Self (e.g. Haste, Cocoon, Mage Armor), 0x02 = Self, 0x04 = Foe (e.g. Finger of Death)
            int targetMask = harmful
                ? (i % 10 == 0 ? 0x04 : 0x400000) // Foe or UndeadFoe
                : (i % 2 == 0 ? 0x03 : 0x02);     // Friend|Self (TT==3!) or Self
            mock.WeenieProps[did] = new MockWeenieProps
            {
                Name = harmful ? $"Harmful Ray {i}" : $"Arcane Ward {i}",
                IsActive = true,
                IsHarmful = harmful && (i % 10 == 0), // Half rely purely on TargetType bitmask 0x400000!
                TargetType = targetMask,
                SpCost = 10 + (int)(i % 20)
            };
            if (i < 90) mock.PreparedSpells.Add(did);
            else mock.KnownSpells.Add(did);
        }

        // Explicit real-DDO bitmask fixtures: Friend|Self (TT=3) retained, Foe-only (TT=4, IsHarmful=false) filtered!
        const uint cocoonTestDid = 0x7100BEE1u;
        const uint fingerOfDeathTestDid = 0x7100BEE2u;
        mock.WeenieProps[cocoonTestDid] = new MockWeenieProps
        {
            Name = "Rejuvenation Cocoon",
            IsActive = true,
            IsHarmful = false,
            TargetType = 0x03, // Friend | Self (bitmask 3)
            SpCost = 12
        };
        mock.WeenieProps[fingerOfDeathTestDid] = new MockWeenieProps
        {
            Name = "Finger of Death",
            IsActive = true,
            IsHarmful = false, // Pure bitmask Foe=0x04 filter check
            TargetType = 0x04,
            SpCost = 45
        };
        mock.PreparedSpells.Add(cocoonTestDid);
        mock.PreparedSpells.Add(fingerOfDeathTestDid);

        // Enhancement, Destiny, Reaper trees (50 abilities)
        var enhDids = new List<uint>();
        var destDids = new List<uint>();
        var reapDids = new List<uint>();
        for (uint i = 0; i < 50; i++)
        {
            uint cellDid = 0x72000000u + i;
            uint actionDid = 0x72100000u + i;
            mock.WeenieProps[cellDid] = new MockWeenieProps { EnhancementCellFeatDid = actionDid };
            mock.WeenieProps[actionDid] = new MockWeenieProps { Name = $"Tree Boost {i}", IsActive = true, TargetType = 0x02 };
            if (i < 20) enhDids.Add(cellDid);
            else if (i < 35) destDids.Add(cellDid);
            else reapDids.Add(cellDid);
        }
        mock.Enhancements.Add(("Eldritch Knight", enhDids));
        mock.DestinyTrees.Add(("Unyielding Sentinel", destDids));
        mock.ReaperTrees.Add(("Grim Barricade", reapDids));

        // Character build feats (30 abilities via 0x10001510 / 0x10001516)
        for (uint i = 0; i < 30; i++)
        {
            uint featDid = 0x73000000u + i;
            mock.WeenieProps[featDid] = new MockWeenieProps { Name = $"Heroic Stance {i}", IsActive = true, TargetType = 0x02 };
            mock.CharacterFeatDids.Add(featDid);
        }

        Task buildScanTask = (Task)scanBuild.Invoke(engine, null)!;
        await buildScanTask;
        Array buildEntries = (Array)buildScanTask.GetType().GetProperty("Result")!.GetValue(buildScanTask)!;
        Assert(buildEntries.Length >= 250, $"Expected >= 250 scanned abilities across 4 sources, got {buildEntries.Length}");

        // Verify ShortcutType==18 weapon set was excluded
        bool hasWeaponSet = false;
        foreach (object e in buildEntries)
        {
            if ((uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == 0x99990001u)
                hasWeaponSet = true;
        }
        Assert(!hasWeaponSet, "ShortcutType == 18 weapon set must be excluded from hotbar build scan");

        Array filteredBeneficial = (Array)filterBuild.Invoke(null, [buildEntries, "Arcane Ward 1", 2, true])!;
        Assert(filteredBeneficial.Length > 0, "FilterBuildAbilities must find beneficial Spell matches");
        Array filteredCocoon = (Array)filterBuild.Invoke(null, [buildEntries, "Rejuvenation Cocoon", 2, true])!;
        Assert(filteredCocoon.Length == 1, $"Real DDO Friend|Self bitmask TT==3 ('Rejuvenation Cocoon') must be RETAINED, got {filteredCocoon.Length}");
        Array filteredFodHidden = (Array)filterBuild.Invoke(null, [buildEntries, "Finger of Death", 2, true])!;
        Assert(filteredFodHidden.Length == 0, $"Foe-only bitmask TT==4 ('Finger of Death') must be FILTERED OUT, got {filteredFodHidden.Length}");
        Array filteredHarmfulHidden = (Array)filterBuild.Invoke(null, [buildEntries, "Harmful Ray", 0, true])!;
        Assert(filteredHarmfulHidden.Length == 0, "Beneficial/Self Only filter must exclude harmful/foe skills");
        Array filteredHarmfulShown = (Array)filterBuild.Invoke(null, [buildEntries, "Harmful Ray", 0, false])!;
        Assert(filteredHarmfulShown.Length == 36, $"Expected 36 harmful rays when beneficialOnly=false, got {filteredHarmfulShown.Length}");
        Pass($"4-source build scan ({buildEntries.Length} abilities, weapon set excluded) + 0x10001A4C bitmask TT==3 retained / TT==4 filtered");

        // --- K. Win+Key Rejection, HotkeyCaptureActive Suppression & Rising-Edge Hotkey Dispatch (Linux-safe 8-arg ctor!) ---
        mock.ActiveEffects.Remove(101); // Death Ward missing again
        mock.ActiveEffects.Remove(102); // Displacement missing again
        await mock.RaiseEffectSuppressAsync(101);
        await mock.RaiseEffectSuppressAsync(102);
        clockOffsetProp.SetValue(engine, 12.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        mock.HotbarInvokes.Clear();

        // 1. Win+Ctrl+Shift+B -> rejected!
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: true, isDown: true);
        Assert(mock.HotbarInvokes.Count == 0, "Win+Key combo must be rejected");

        // 2. KeyUp -> rejected!
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert(mock.HotbarInvokes.Count == 0, "KeyUp must not trigger cast");

        // 3. HotkeyCaptureActive == true -> lock-free setter + suppressed + post-capture OS key-repeat suppressed (Bug #4)!
        FieldInfo gateField = engineType.GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object engineGate = gateField.GetValue(engine)!;
        lock (engineGate)
        {
            // Verify HotkeyCaptureActive setter does NOT acquire _gate (must complete immediately on another thread!)
            Task setTask = Task.Run(() => captureProp.SetValue(engine, true));
            Assert(setTask.Wait(1000), "HotkeyCaptureActive setter must be 100% lock-free (must not block on _gate)");
        }
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 0, "HotkeyCaptureActive must suppress hotkey dispatch");
        captureProp.SetValue(engine, false);

        // Post-capture held-key OS auto-repeat (KeyDown without intervening KeyUp) MUST NOT fire a false cast!
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 0, "Post-capture held key-repeat KeyDown without KeyUp must be suppressed");

        // Release key, then fresh rising-edge KeyDown -> with default SingleButtonCastAll=true, starts Cast All and fires Buff #1!
        Assert((bool)settingsType.GetProperty("SingleButtonCastAll")!.GetValue(readSettings.Invoke(engine, null)!)!,
            "SingleButtonCastAll must default to true");
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 1, $"Expected exactly 1 initial cast on rising-edge KeyDown, got {mock.HotbarInvokes.Count}");
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is not null,
            "Default Ctrl+Shift+B must start sequential Cast All (SingleButtonCastAll=true)");
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 1, "Repeated KeyDown without KeyUp must be ignored (rising-edge only)");
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);

        // Bug #1 fix: OnHotbarUsage alone must NOT confirm Buff #1 (fires on UI click even when DDO rejects as busy/CD);
        // genuine server acceptance (OnRunScript) confirms Buff #1 -> advance past windup/GCD -> Buff #2 (Displacement) fires automatically from ONE press!
        await mock.RaiseHotbarUsageAsync(0, 0, 0x70001001u);
        await mock.RaiseRunScriptAsync(mock.CharacterId);
        clockOffsetProp.SetValue(engine, 13.4);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 2 && mock.HotbarInvokes[1].Slot == 1,
            $"Single Ctrl+Shift+B press must cast Buff #1 -> Buff #2 sequentially, got count={mock.HotbarInvokes.Count}");

        // Second rising-edge Ctrl+Shift+B toggles active sequence OFF cleanly!
        clockOffsetProp.SetValue(engine, 13.7);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "Second press of Ctrl+Shift+B must toggle active Cast All OFF cleanly");

        // /bb single off -> SingleButtonCastAll=false -> Ctrl+Shift+B casts 1 single buff per tap!
        mock.ChatMessages.Clear();
        await mock.InvokeChatCommandAsync("bb", "single off");
        Assert(!(bool)settingsType.GetProperty("SingleButtonCastAll")!.GetValue(readSettings.Invoke(engine, null)!)!,
            "/bb single off must set SingleButtonCastAll=false");
        mock.HotbarInvokes.Clear();
        clockOffsetProp.SetValue(engine, 18.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert(mock.HotbarInvokes.Count == 1, $"SingleButtonCastAll=false: Ctrl+Shift+B must cast 1 buff, got {mock.HotbarInvokes.Count}");
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "SingleButtonCastAll=false: Ctrl+Shift+B must NOT start CastSequence");
        clockOffsetProp.SetValue(engine, 19.6);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 1, "SingleButtonCastAll=false: subsequent ticks must NOT auto-cast Buff #2");
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert(mock.HotbarInvokes.Count == 2, "SingleButtonCastAll=false: second press casts Buff #2");

        // Restore /bb single on
        await mock.InvokeChatCommandAsync("bb", "single on");
        Assert((bool)settingsType.GetProperty("SingleButtonCastAll")!.GetValue(readSettings.Invoke(engine, null)!)!,
            "/bb single on must restore SingleButtonCastAll=true");
        Pass("Pure-managed 8-arg HotKeyEventArgs: Win+Key/KeyUp rejection, lock-free capture, SingleButtonCastAll sequential default + toggle off + /bb single off 1-per-tap");

        // --- K2. v1.1.0: DDO GCD/Stage/ProgressBar Gate, 0.5s Retry-Until-DH-Confirms, CastAllPreFightHotkey & User-Action Hard-Stops ---
        Type hkBindingType = pluginAsm.GetType("VoK.BuffBot.HotkeyBinding")!;
        object sCastAll = readSettings.Invoke(engine, null)!;
        settingsType.GetProperty("CastAllHotkey")!.SetValue(sCastAll, Activator.CreateInstance(hkBindingType, [0x41, true, true, false]));     // Ctrl+Shift+A
        settingsType.GetProperty("CastAllPreFightHotkey")!.SetValue(sCastAll, Activator.CreateInstance(hkBindingType, [0x50, true, true, false])); // Ctrl+Shift+P
        settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sCastAll, 1.0);
        settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sCastAll, 0.8);
        settingsType.GetProperty("CastRetryIntervalSeconds")!.SetValue(sCastAll, 0.5);
        settingsType.GetProperty("StopCastAllOnUserAction")!.SetValue(sCastAll, true);
        saveSettings.Invoke(engine, [sCastAll]);

        mock.ActiveEffects.Clear();
        await mock.RaiseEffectSuppressAsync(101);
        await mock.RaiseEffectSuppressAsync(102);
        await mock.RaiseEffectSuppressAsync(103);
        await mock.RaiseEffectSuppressAsync(201);
        await mock.RaiseEffectSuppressAsync(202);
        clockOffsetProp.SetValue(engine, 30.0);

        // Progress bar blocks while active and auto-clears at 10.0s safety cap (missed OnProgressStop)
        await mock.RaiseProgressStartAsync("Using Scroll...");
        Assert((bool)getHud.Invoke(engine, null)!.GetType().GetProperty("IsActivelyCasting")!.GetValue(getHud.Invoke(engine, null)!)!,
            "OnProgressStart sets IsActivelyCasting=true");
        clockOffsetProp.SetValue(engine, 40.5);
        evalNow.Invoke(engine, null);
        Assert(!(bool)getHud.Invoke(engine, null)!.GetType().GetProperty("IsActivelyCasting")!.GetValue(getHud.Invoke(engine, null)!)!,
            "Progress bar 10.0s safety cap clears IsActivelyCasting even if OnProgressStop was missed");

        // Hydrated Spell_CastStage=2 + Server Spell GCD blocks; OnProgressStart/OnProgressStop MUST preserve hydrated server GCD & stage!
        mock.ServerTimestamp = 8000.0;
        mock.EntityDoubleProps[SpellGlobalCooldownTimerPropId] = 8001.0;
        mock.EntityInt32Props[SpellCastStagePropId] = 2;
        clockOffsetProp.SetValue(engine, 50.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        object snapServerCast = getHud.Invoke(engine, null)!;
        Assert((bool)snapServerCast.GetType().GetProperty("IsActivelyCasting")!.GetValue(snapServerCast)!, "Hydrated 0x10000B7B=2 sets IsActivelyCasting");
        Assert((double)snapServerCast.GetType().GetProperty("GlobalCooldownRemainingSeconds")!.GetValue(snapServerCast)! > 0.8, "Hydrated 0x10001DCE reports Spell GCD");
        await mock.RaiseProgressStartAsync("Using Scroll...");
        await mock.RaiseProgressStopAsync("Using Scroll...");
        object snapAfterProgStop = getHud.Invoke(engine, null)!;
        Assert((bool)snapAfterProgStop.GetType().GetProperty("IsActivelyCasting")!.GetValue(snapAfterProgStop)!,
            "OnProgressStop must NOT clobber hydrated Spell_CastStage=2");
        Assert((double)snapAfterProgStop.GetType().GetProperty("GlobalCooldownRemainingSeconds")!.GetValue(snapAfterProgStop)! > 0.8,
            "OnProgressStop must NOT clobber hydrated 0x10001DCE server Spell GCD");
        mock.EntityDoubleProps.Clear();
        mock.EntityInt32Props[SpellCastStagePropId] = 0;
        clockOffsetProp.SetValue(engine, 52.0);
        await (Task)tickOnce.Invoke(engine, null)!;

        // Start CastAll via Ctrl+Shift+A -> Attempt #1 fires immediately; ignored on #1 & #2 -> 0.5s retry #3 confirmed via OnHotbarUsage + OnEffectExpress -> advances to Buff #2!
        mock.HotbarInvokes.Clear();
        mock.ActionInvokes.Clear();
        clockOffsetProp.SetValue(engine, 60.0);
        await mock.RaiseSdkKeyAsync(0x41, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x41, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert(mock.HotbarInvokes.Count == 1 && mock.HotbarInvokes[0].Slot == 0u, "CastAllHotkey fires Attempt #1 for Death Ward (bar 0 slot 0)");

        // Audit #224 regression: concurrent/re-entrant ExecuteSequenceAttempt within CastRetryIntervalSeconds MUST bail cleanly without double-invoking!
        MethodInfo execSeqAttempt = engineType.GetMethod("ExecuteSequenceAttempt", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object dwDef = ((Array)settingsType.GetProperty("Buffs")!.GetValue(readSettings.Invoke(engine, null)!)!).GetValue(0)!;
        Type obsType = pluginAsm.GetType("VoK.BuffBot.ActiveBuffObservation")!;
        Array emptyObs = Array.CreateInstance(obsType, 0);
        clockOffsetProp.SetValue(engine, 60.05);
        object dupAttemptRes = execSeqAttempt.Invoke(engine, [dwDef, null, mock.CharacterId, emptyObs])!;
        Assert(!(bool)dupAttemptRes.GetType().GetField("Item1")!.GetValue(dupAttemptRes)!,
            "Concurrent ExecuteSequenceAttempt within retry interval must bail cleanly (Dispatched=false)");
        Assert(mock.HotbarInvokes.Count == 1,
            "Concurrent ExecuteSequenceAttempt must NOT double-invoke InvokeHotbar or burn a second retry");

        // InputState.Released must NEVER cancel CastAll!
        clockOffsetProp.SetValue(engine, 60.35);
        await mock.RaiseUserInputStateAsync(100u, pressed: false, timestamp: 1UL);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is not null,
            "OnUserInputState(Released) must NEVER cancel CastAll");

        // Retry #2 at +0.55s -> still targets Death Ward (slot 0)!
        clockOffsetProp.SetValue(engine, 60.55);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 2 && mock.HotbarInvokes[1].Slot == 0u, "0.5s retry #2 keeps targeting unconfirmed Death Ward");

        // Retry #3 at +1.10s -> DH confirms via OnHotbarUsage(bar 0, slot 0) + duplicate echo within 0.50s MUST NOT self-cancel!
        clockOffsetProp.SetValue(engine, 61.10);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 3 && mock.HotbarInvokes[2].Slot == 0u, "0.5s retry #3 fires Death Ward");
        await mock.RaiseHotbarUsageAsync(bar: 0u, slot: 0u, refDid: outerDeathWardDid);
        clockOffsetProp.SetValue(engine, 61.15);
        await mock.RaiseHotbarUsageAsync(bar: 0u, slot: 0u, refDid: outerDeathWardDid);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is not null,
            "Duplicate OnHotbarUsage echo within 0.50s must NOT self-cancel CastSequence");
        mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Expiration = DateTime.UtcNow.AddMinutes(5) };
        await mock.RaiseEffectExpressAsync(101, 0x55000001, 300f, "Death Ward");

        // At +1.60s (inside 1.0s post-confirm animation delay): waits before Buff #2!
        clockOffsetProp.SetValue(engine, 61.60);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 3, "Post-confirm animation delay holds before Buff #2");

        // At +2.20s (past 1.0s animation delay): advances cleanly to Buff #2 (Displacement, slot 1)!
        clockOffsetProp.SetValue(engine, 62.20);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 4 && mock.HotbarInvokes[3].Slot == 1u, "Advances cleanly to Buff #2 (Displacement) after Buff #1 confirmed & animation cleared");

        // Hard-stop #1 (v1.1.2 safe managed event): OnUserInput outside guard window aborts immediately with 0 native movement getter calls!
        clockOffsetProp.SetValue(engine, 62.80);
        await mock.RaiseUserInputAsync(100u, timestamp: 10UL);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "OnUserInput outside guard window hard-stops CastAll immediately");
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == 4, "0 casts dispatched after OnUserInput hard-stop");

        // Hard-stop #2: Unsolicited OnHotbarUsage on another slot aborts immediately!
        clockOffsetProp.SetValue(engine, 65.0);
        await mock.InvokeChatCommandAsync("bb", "castall");
        int countBeforeUnsolicited = mock.HotbarInvokes.Count;
        await mock.RaiseHotbarUsageAsync(bar: 3u, slot: 8u, refDid: 0x70009999u);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "Unsolicited OnHotbarUsage hard-stops CastAll immediately");
        clockOffsetProp.SetValue(engine, 66.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == countBeforeUnsolicited, "0 casts after unsolicited OnHotbarUsage");

        // Hard-stop #3: OnUserInputState(Pressed) outside guard window aborts immediately!
        clockOffsetProp.SetValue(engine, 70.0);
        await mock.InvokeChatCommandAsync("bb", "castall");
        int countBeforePressed = mock.HotbarInvokes.Count;
        clockOffsetProp.SetValue(engine, 70.35);
        await mock.RaiseUserInputStateAsync(100u, pressed: true, timestamp: 2UL);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "OnUserInputState(Pressed) outside guard window hard-stops CastAll immediately");
        clockOffsetProp.SetValue(engine, 71.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.HotbarInvokes.Count == countBeforePressed, "0 casts after OnUserInputState(Pressed) hard-stop");

        // Hard-stop #4: CastAllPreFightHotkey arms PreFight + casts, then KeyDown(Escape) aborts immediately!
        clockOffsetProp.SetValue(engine, 75.0);
        mock.ActionInvokes.Clear();
        await mock.RaiseSdkKeyAsync(0x50, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x50, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        Assert((bool)getHud.Invoke(engine, null)!.GetType().GetProperty("PreFightArmed")!.GetValue(getHud.Invoke(engine, null)!)!,
            "CastAllPreFightHotkey auto-arms PreFight window");
        Assert(mock.ActionInvokes.Contains((prepActionDid, mock.CharacterId)), "CastAllPreFightHotkey dispatches Tenser's");
        int actionCountBeforeEsc = mock.ActionInvokes.Count;
        await mock.RaiseSdkKeyAsync(0x1B, ctrl: false, shift: false, alt: false, win: false, isDown: true);
        await mock.RaiseSdkKeyAsync(0x1B, ctrl: false, shift: false, alt: false, win: false, isDown: false);
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
            "KeyDown(Escape) hard-stops CastAll immediately");
        clockOffsetProp.SetValue(engine, 76.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert(mock.ActionInvokes.Count == actionCountBeforeEsc, "0 casts after Escape hard-stop");

        // /bb stop, /bb retry, /bb delay, /bb gcd commands
        await mock.InvokeChatCommandAsync("bb", "stop");
        await mock.InvokeChatCommandAsync("bb", "retry 0.40");
        await mock.InvokeChatCommandAsync("bb", "delay 0.65");
        await mock.InvokeChatCommandAsync("bb", "gcd 0.75");
        object tunedSettings = readSettings.Invoke(engine, null)!;
        Assert(Math.Abs((double)settingsType.GetProperty("CastRetryIntervalSeconds")!.GetValue(tunedSettings)! - 0.40) < 1e-6, "/bb retry persisted 0.40");
        Assert(Math.Abs((double)settingsType.GetProperty("CastAnimationDelaySeconds")!.GetValue(tunedSettings)! - 0.65) < 1e-6, "/bb delay persisted 0.65");
        Assert(Math.Abs((double)settingsType.GetProperty("GlobalCooldownFloorSeconds")!.GetValue(tunedSettings)! - 0.75) < 1e-6, "/bb gcd persisted 0.75");
        Pass("v1.1.0 DH 5 GCD/Stage/ProgressBar gate, 0.5s retry-until-DH-confirms, CastAllPreFightHotkey, /bb commands & user-action hard-stops");

        // --- K3. v1.1.0: Per-Buff Extend Metamagic (Strict CharacterHasExtend + SupportsExtend Gating & SetHotbarShortcut Sync) ---
        MethodInfo setExtendMode = engineType.GetMethod("SetBuffExtendMode", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo addOrUpdateBuff = engineType.GetMethod("AddOrUpdateBuff", BindingFlags.Instance | BindingFlags.NonPublic)!;
        PropertyInfo charHasExtendProp = engineType.GetProperty("CharacterHasExtend", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object extStd = Enum.Parse(buffExtendType, "Standard");
        object extOn = Enum.Parse(buffExtendType, "AlwaysOn");
        object extOff = Enum.Parse(buffExtendType, "AlwaysOff");

        const uint hasteHotbarDid = 0x70000678u;
        const uint nonExtendAbilityDid = 0x70019991u;
        mock.WeenieProps[hasteHotbarDid] = new MockWeenieProps
        {
            Name = "Haste",
            IsActive = true,
            SpellMetamagicFlags = 0xB1 // bit 0x1 (Extend) set
        };
        mock.WeenieProps[nonExtendAbilityDid] = new MockWeenieProps
        {
            Name = "Shield Clickie",
            IsActive = true,
            SpellMetamagicFlags = 0x10 // Quicken only, NO bit 0x1 (Extend)
        };
        mock.HotbarSlots.RemoveAll(s => s.Bar == 0u && (s.Slot == 2u || s.Slot == 3u));
        mock.HotbarSlots.Add(new MockHotbarSlot
        {
            Bar = 0u,
            Slot = 2u, // Bar 1 Slot 3
            ShortcutType = 2u,
            ReferenceDid = hasteHotbarDid,
            MetamagicsOn = 0x0010, // Quicken ON
            MetamagicsOff = 0x0001 // Extend OFF
        });
        mock.HotbarSlots.Add(new MockHotbarSlot
        {
            Bar = 0u,
            Slot = 3u, // Bar 1 Slot 4
            ShortcutType = 2u,
            ReferenceDid = nonExtendAbilityDid,
            MetamagicsOn = 0x0000,
            MetamagicsOff = 0x0000
        });

        // 1. Non-Extend character (0x1000203D == 0, no Extend feat in build/trees/hotbar)
        mock.EntityInt32Props[FeatMetamagicExtendPropId] = 0;
        mock.CharacterFeatDids.Clear();
        mock.SetHotbarShortcutCalls.Clear();
        mock.ActiveEffects.Clear();
        await mock.RaiseEffectSuppressAsync(101);
        await mock.RaiseHotbarChangeAsync(0u, 2u);
        clockOffsetProp.SetValue(engine, 80.0);
        await (Task)tickOnce.Invoke(engine, null)!;

        Assert(!(bool)charHasExtendProp.GetValue(engine)!, "Non-Extend character must report CharacterHasExtend == false");
        Assert(!(bool)getHud.Invoke(engine, null)!.GetType().GetProperty("CharacterHasExtend")!.GetValue(getHud.Invoke(engine, null)!)!,
            "HUD snapshot must report CharacterHasExtend == false");

        // Pre-load ExtendMode=AlwaysOn on a hotbar buff to prove cast-time NEVER calls SetHotbarShortcut when !CharacterHasExtend!
        object sExtTest = readSettings.Invoke(engine, null)!;
        Array extBuffArr = Array.CreateInstance(buffDefType, 2);
        extBuffArr.SetValue(MakeBuff("haste-hb", "Haste", 0, 1, 3, 0u, extendMode: 1), 0);          // AlwaysOn pre-loaded
        extBuffArr.SetValue(MakeBuff("non-ext", "Shield Clickie", 0, 1, 4, 0u, extendMode: 0), 1); // Standard
        settingsType.GetProperty("Buffs")!.SetValue(sExtTest, extBuffArr);
        saveSettings.Invoke(engine, [sExtTest]);
        clockOffsetProp.SetValue(engine, 81.0);
        await (Task)tickOnce.Invoke(engine, null)!;

        // Refuses SetBuffExtendMode and /bb extend on non-Extend character
        object refuseNonExt = setExtendMode.Invoke(engine, ["non-ext", extOn])!;
        Assert(!(bool)refuseNonExt.GetType().GetField("Item1")!.GetValue(refuseNonExt)!, "SetBuffExtendMode must reject non-Extend character");
        Assert(((string)refuseNonExt.GetType().GetField("Item2")!.GetValue(refuseNonExt)!).Contains("Extend Spell feat", StringComparison.OrdinalIgnoreCase),
            "Refusal message must explain missing Extend Spell feat");
        mock.ChatMessages.Clear();
        await mock.InvokeChatCommandAsync("bb", "extend non-ext on");
        Assert(mock.ChatMessages.Any(m => m.Contains("Extend Spell feat", StringComparison.OrdinalIgnoreCase)),
            "/bb extend must reject non-Extend character");

        // Casting pre-loaded AlwaysOn buff on non-Extend character MUST NEVER call SetHotbarShortcut!
        mock.HotbarInvokes.Clear();
        mock.SetHotbarShortcutCalls.Clear();
        clockOffsetProp.SetValue(engine, 85.0);
        object castNoFeat = castNext.Invoke(engine, [null, false])!;
        Assert((bool)castNoFeat.GetType().GetField("Item1")!.GetValue(castNoFeat)!, "Cast still dispatches on non-Extend character");
        Assert(mock.SetHotbarShortcutCalls.Count == 0,
            $"Non-Extend character must NEVER call SetHotbarShortcut even when profile had AlwaysOn (saw {mock.SetHotbarShortcutCalls.Count})");

        // 2. Extend character via 0x1000203D == 1 -> enables AlwaysOn on Haste (preserving Quicken 0x0010, clearing Off 0x0001 -> 0x0011/0x0000)
        mock.EntityInt32Props[FeatMetamagicExtendPropId] = 1;
        clockOffsetProp.SetValue(engine, 88.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert((bool)charHasExtendProp.GetValue(engine)!, "0x1000203D == 1 must set CharacterHasExtend == true");
        Assert((bool)getHud.Invoke(engine, null)!.GetType().GetProperty("CharacterHasExtend")!.GetValue(getHud.Invoke(engine, null)!)!,
            "HUD snapshot must report CharacterHasExtend == true");

        // Reset haste-hb to Standard first so transition to AlwaysOn writes hotbar immediately
        _ = setExtendMode.Invoke(engine, ["haste-hb", extStd]);
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOn = 0x0010;
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOff = 0x0001;
        mock.SetHotbarShortcutCalls.Clear();

        object acceptHaste = setExtendMode.Invoke(engine, ["haste-hb", extOn])!;
        Assert((bool)acceptHaste.GetType().GetField("Item1")!.GetValue(acceptHaste)!, "SetBuffExtendMode(AlwaysOn) must succeed on extendable Haste");
        Assert(mock.SetHotbarShortcutCalls.Count == 1, $"Expected 1 SetHotbarShortcut call, got {mock.SetHotbarShortcutCalls.Count}");
        var call1 = mock.SetHotbarShortcutCalls[0];
        Assert(call1 == (0u, 2u, 2u, hasteHotbarDid, (ushort)0x0011, (ushort)0x0000),
            $"Expected SetHotbarShortcut(0, 2, 2, 0x{hasteHotbarDid:X}, 0x0011, 0x0000), got {call1}");

        // Rejects non-extendable ability (0x1000204C = 0x10 without bit 0x1)
        mock.SetHotbarShortcutCalls.Clear();
        object refuseUnsupported = setExtendMode.Invoke(engine, ["non-ext", extOn])!;
        Assert(!(bool)refuseUnsupported.GetType().GetField("Item1")!.GetValue(refuseUnsupported)!,
            "SetBuffExtendMode(AlwaysOn) must reject ability without bit 0x1 on 0x1000204C");
        Assert(((string)refuseUnsupported.GetType().GetField("Item2")!.GetValue(refuseUnsupported)!).Contains("does not accept Extend Spell", StringComparison.OrdinalIgnoreCase),
            "Refusal message must state ability does not accept Extend Spell");
        Assert(mock.SetHotbarShortcutCalls.Count == 0, "Rejected ability must NOT call SetHotbarShortcut");

        // /bb extend off -> 0x0010 / 0x0001, then /bb extend std -> 0x0010 / 0x0000
        await mock.InvokeChatCommandAsync("bb", "extend haste-hb off");
        Assert(mock.SetHotbarShortcutCalls.Last() == (0u, 2u, 2u, hasteHotbarDid, (ushort)0x0010, (ushort)0x0001),
            "/bb extend off must set MetamagicsOn=0x0010, MetamagicsOff=0x0001");
        await mock.InvokeChatCommandAsync("bb", "extend haste-hb std");
        Assert(mock.SetHotbarShortcutCalls.Last() == (0u, 2u, 2u, hasteHotbarDid, (ushort)0x0010, (ushort)0x0000),
            "/bb extend std must clear bit 0x0001 while preserving Quicken 0x0010");

        // Cast-time sync during CastSequence: set haste-hb AlwaysOn, drift hotbar to (0x0010, 0x0001), start CastAll -> syncs to 0x0011/0x0000 without self-cancelling!
        _ = setExtendMode.Invoke(engine, ["haste-hb", extOn]);
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOn = 0x0010;
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOff = 0x0001;
        mock.SetHotbarShortcutCalls.Clear();
        mock.HotbarInvokes.Clear();
        clockOffsetProp.SetValue(engine, 92.0);
        await mock.InvokeChatCommandAsync("bb", "castall");
        Assert(mock.SetHotbarShortcutCalls.Count == 1
            && mock.SetHotbarShortcutCalls[0] == (0u, 2u, 2u, hasteHotbarDid, (ushort)0x0011, (ushort)0x0000),
            "CastSequence must sync drifted hotbar slot to 0x0011/0x0000 right before InvokeHotbar");
        Assert(mock.HotbarInvokes.Count == 1 && mock.HotbarInvokes[0].Slot == 2u, "CastSequence must invoke Haste slot after Extend sync");
        await mock.RaiseUserInputStateAsync(100u, pressed: true, timestamp: 99UL); // within DispatchInputGuardSeconds
        Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is not null,
            "SetHotbarShortcut guard must prevent CastSequence self-cancellation");
        await mock.InvokeChatCommandAsync("bb", "stop");

        // AddOrUpdateBuff from hotbar slot with MetamagicsOn & 0x0001 initializes ExtendMode = AlwaysOn
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOn = 0x0011;
        mock.HotbarSlots.Single(s => s.Bar == 0u && s.Slot == 2u).MetamagicsOff = 0x0000;
        await mock.RaiseHotbarChangeAsync(0u, 2u);
        clockOffsetProp.SetValue(engine, 95.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        addOrUpdateBuff.Invoke(engine, [MakeBuff("haste-imported", "Haste Imported", 1, 1, 3, 0u, extendMode: 0)]);
        object importedDef = ((Array)settingsType.GetProperty("Buffs")!.GetValue(readSettings.Invoke(engine, null)!)!)
            .Cast<object>().Single(b => (string)b.GetType().GetProperty("Id")!.GetValue(b)! == "haste-imported");
        Assert(importedDef.GetType().GetProperty("ExtendMode")!.GetValue(importedDef)!.ToString() == "AlwaysOn",
            "Importing buff from hotbar slot with MetamagicsOn & 0x0001 must initialize ExtendMode=AlwaysOn");

        // Also verify feat-array detection (0x70002EDE) when 0x1000203D == 0 + OnLevelup refresh
        mock.EntityInt32Props[FeatMetamagicExtendPropId] = 0;
        mock.CharacterFeatDids.Add(ExtendSpellFeatDid);
        await mock.RaiseLevelupAsync();
        clockOffsetProp.SetValue(engine, 96.0);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert((bool)charHasExtendProp.GetValue(engine)!, "Build feat 0x70002EDE (Extend Spell) must set CharacterHasExtend == true");
        Pass("v1.1.0 DH 5 Per-Buff Extend: CharacterHasExtend (0x1000203D & 0x70002EDE), SupportsExtend (0x1000204C), SetHotbarShortcut bit-preserving sync & CastSequence non-self-cancel");

        // Restore Ori's original 4 buffs and clean Extend flags before Section L/M
        mock.CharacterFeatDids.Clear();
        mock.EntityInt32Props[FeatMetamagicExtendPropId] = 1; // keep Extend=true on Ori so Section M verifies CharA(Extend) -> CharB(non-Extend) reset!
        object sRestoreOri = readSettings.Invoke(engine, null)!;
        settingsType.GetProperty("Buffs")!.SetValue(sRestoreOri, buffArr);
        saveSettings.Invoke(engine, [sRestoreOri]);
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert((bool)charHasExtendProp.GetValue(engine)!, "Ori has CharacterHasExtend == true prior to character swap");

        // --- K4. v1.2.0: Zero Per-Tick GetActiveEffects() Polling, Bounded Weenie Cache, Pure Event Lifecycle & OnHotbarChange ---
        {
            const int stoneskinEffectDid = 0x7700AA01;
            mock.WeenieProps[unchecked((uint)stoneskinEffectDid)] = new MockWeenieProps
            {
                EffectName = "Stoneskin",
                IsGuildBuff = false
            };

            // Add Stoneskin to watched buffs & settle 1 tick so we measure steady-state ticks cleanly
            object sZeroPoll = readSettings.Invoke(engine, null)!;
            Array zpBuffs = Array.CreateInstance(buffDefType, 2);
            zpBuffs.SetValue(MakeBuff("death-ward", "Death Ward", 0, 1, 1, 0u), 0);
            zpBuffs.SetValue(MakeBuff("stoneskin", "Stoneskin", 0, 1, 2, 0u, effDids: [stoneskinEffectDid]), 1);
            settingsType.GetProperty("Buffs")!.SetValue(sZeroPoll, zpBuffs);
            settingsType.GetProperty("EarlyRefreshSeconds")!.SetValue(sZeroPoll, 12.0);
            settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sZeroPoll, 0.0);
            settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sZeroPoll, 0.0);
            saveSettings.Invoke(engine, [sZeroPoll]);
            await (Task)tickOnce.Invoke(engine, null)!;

            int activeCallsBefore = mock.GetActiveEffectsCallCount;
            int hotbarCallsBefore = mock.GetHotbarMapCallCount;
            mock.WeeniePropCallCounts.Remove(unchecked((uint)stoneskinEffectDid));

            // 1. Express Stoneskin (60s duration, AblativeReduction = 150) via OnEffectExpress
            clockOffsetProp.SetValue(engine, 200.0);
            await mock.RaiseEffectExpressAsync(301, stoneskinEffectDid, 60f, ablativeReduction: 150);
            object stExpressed = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert(stExpressed.GetType().GetProperty("State")!.GetValue(stExpressed)!.ToString() == "Active", "OnEffectExpress marks Stoneskin Active");
            Assert((int)stExpressed.GetType().GetProperty("AblativeReduction")!.GetValue(stExpressed)! == 150, "OnEffectExpress captures AblativeReduction=150");
            Assert(mock.WeeniePropCallCounts.GetValueOrDefault(unchecked((uint)stoneskinEffectDid)) == 1,
                "First OnEffectExpress reads GetWeenieProperties(effectDid) exactly once");

            // 2. Run 16 consecutive idle ticks across 50s -> countdown projects purely in memory to Expiring (10s <= 12s) with 0 GetActiveEffects & 0 GetHotbarMap calls!
            for (int tick = 1; tick <= 16; tick++)
            {
                clockOffsetProp.SetValue(engine, 200.0 + tick * (50.0 / 16.0));
                await (Task)tickOnce.Invoke(engine, null)!;
            }
            Assert(mock.GetActiveEffectsCallCount == activeCallsBefore,
                $"Zero GetActiveEffects() calls allowed across 16 idle ticks (delta={mock.GetActiveEffectsCallCount - activeCallsBefore})");
            Assert(mock.GetHotbarMapCallCount == hotbarCallsBefore,
                $"Zero GetHotbarMap() calls allowed across 16 steady-state ticks without OnHotbarChange (delta={mock.GetHotbarMapCallCount - hotbarCallsBefore})");
            object stExpiring = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert(stExpiring.GetType().GetProperty("State")!.GetValue(stExpiring)!.ToString() == "Expiring",
                "In-memory countdown projection transitions Stoneskin Active -> Expiring with 0 GetActiveEffects() calls");

            // 3. OnEffectUpdateDuration (pause holds remaining across +20s; unpause resumes) + OnEffectAblativeUse
            clockOffsetProp.SetValue(engine, 260.0);
            await mock.RaiseEffectUpdateDurationAsync(301, remainingSeconds: 30, originalDuration: 60f, isPaused: true);
            clockOffsetProp.SetValue(engine, 280.0); // +20s while paused -> must stay 30s Active!
            await (Task)tickOnce.Invoke(engine, null)!;
            object stPaused = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert((bool)stPaused.GetType().GetProperty("IsPaused")!.GetValue(stPaused)!, "OnEffectUpdateDuration sets IsPaused=true");
            Assert(Math.Abs(((double?)stPaused.GetType().GetProperty("RemainingSeconds")!.GetValue(stPaused)!)!.Value - 30.0) < 0.25,
                "Paused effect holds remaining seconds across +20s");

            await mock.RaiseEffectAblativeUseAsync(301, damageAmount: 60);
            object stAbl1 = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert((int)stAbl1.GetType().GetProperty("AblativeReduction")!.GetValue(stAbl1)! == 90,
                "OnEffectAblativeUse(60) reduces AblativeReduction 150 -> 90");
            await mock.RaiseEffectAblativeUseAsync(301, damageAmount: 200);
            object stAbl2 = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert((int)stAbl2.GetType().GetProperty("AblativeReduction")!.GetValue(stAbl2)! == 0,
                "OnEffectAblativeUse floors AblativeReduction at 0");

            // Unpause and re-express same EffectDid -> GetWeenieProperties call count stays 1 (cached!)
            await mock.RaiseEffectUpdateDurationAsync(301, remainingSeconds: 25, originalDuration: 60f, isPaused: false);
            await mock.RaiseEffectExpressAsync(301, stoneskinEffectDid, 60f, ablativeReduction: 120);
            Assert(mock.WeeniePropCallCounts.GetValueOrDefault(unchecked((uint)stoneskinEffectDid)) == 1,
                $"Repeated OnEffectExpress/Duration/ticks must NOT re-call GetWeenieProperties for cached EffectDid (count={mock.WeeniePropCallCounts.GetValueOrDefault(unchecked((uint)stoneskinEffectDid))})");

            // 4. OnEffectSuppress transitions Stoneskin -> Missing with 0 GetActiveEffects() calls
            await mock.RaiseEffectSuppressAsync(301);
            object stSuppressed = GetStatusById(getHud.Invoke(engine, null)!, "stoneskin");
            Assert(stSuppressed.GetType().GetProperty("State")!.GetValue(stSuppressed)!.ToString() == "Missing",
                "OnEffectSuppress transitions Stoneskin -> Missing");
            Assert(mock.GetActiveEffectsCallCount == activeCallsBefore,
                "Full event lifecycle (Express -> Project -> Pause -> Ablative -> Suppress) used 0 GetActiveEffects() calls");

            // 5. Active CastSequence (100ms cadence) across 6 ticks also does 0 GetActiveEffects() calls!
            await mock.InvokeChatCommandAsync("bb", "castall");
            for (int tick = 1; tick <= 6; tick++)
            {
                clockOffsetProp.SetValue(engine, 280.0 + tick * 0.1);
                await (Task)tickOnce.Invoke(engine, null)!;
            }
            await mock.InvokeChatCommandAsync("bb", "stop");
            Assert(mock.GetActiveEffectsCallCount == activeCallsBefore,
                "Active CastSequence ticks must make 0 GetActiveEffects() calls");

            // 6. OnHotbarChange triggers exactly 1 GetHotbarMap() refresh on the next tick!
            int hbBeforeEvent = mock.GetHotbarMapCallCount;
            await mock.RaiseHotbarChangeAsync(0u, 0u);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.GetHotbarMapCallCount == hbBeforeEvent + 1,
                $"OnHotbarChange must trigger exactly 1 GetHotbarMap() refresh (delta={mock.GetHotbarMapCallCount - hbBeforeEvent})");
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.GetHotbarMapCallCount == hbBeforeEvent + 1,
                "Subsequent tick after OnHotbarChange must NOT re-poll GetHotbarMap()");

            Pass("v1.2.0 DH 5 zero per-tick GetActiveEffects() polling (16 idle + 6 sequence ticks), bounded static weenie cache (1 read/DID), full event lifecycle & OnHotbarChange");
        }

        // --- K5. v1.2.0: Full DH5 Per-Spell Cooldown Spec (Sections 1-5), CastBuffById Gate & Priority Retry ---
        {
            MethodInfo castById = engineType.GetMethod("CastBuffById", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Section 1a: Watch-out — GetUInt32PropertyValue == null & GetInt32PropertyValue == null, ONLY GetProperty<IUInt32Property> returns timers,
            // AND non-uint property throwing InvalidCastException on GetProperty<IUInt32Property> is handled safely!
            const uint watchOutSpellDid = 0x70055001u;
            const uint watchOutTimer1 = 0x10001F2Cu;
            const uint watchOutTimer2 = 0x10001DCEu;
            const uint watchOutTimer3 = 0x10001DCFu;
            mock.WeenieProps[watchOutSpellDid] = new MockWeenieProps
            {
                Name = "WatchOut Haste",
                IsActive = true,
                CooldownTimer1 = watchOutTimer1,
                CooldownTimer2 = watchOutTimer2,
                CooldownTimer3 = watchOutTimer3,
                CooldownDuration1 = 12.0,
                ExposeTimersOnlyViaGenericGetProperty = true,
                ThrowInvalidCastOnGenericGetProperty = true
            };
            object watchMeta = resolveMeta.Invoke(engine, [watchOutSpellDid])!;
            uint[] watchTimers = (uint[])watchMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(watchMeta)!;
            Assert(watchTimers.Length == 3 && watchTimers[0] == watchOutTimer1 && watchTimers[1] == watchOutTimer2 && watchTimers[2] == watchOutTimer3,
                $"Section 1 watch-out must resolve all 3 timers via GetProperty<IUInt32Property> even when GetUInt32PropertyValue==null (got {watchTimers.Length})");
            Assert(!(bool)watchMeta.GetType().GetProperty("MetadataReadFailed")!.GetValue(watchMeta)!,
                "InvalidCastException on non-uint properties must not fail metadata resolution");

            // Section 1b: Item Hotbar Shortcut (ShortcutType == 2, ItemIid != 0) precedence:
            // Item (0x10001AE9) -> Item's Spell_Master (0x100011CB) -> Base!
            const uint clickyItemDid = 0x70066001u;
            const uint clickyActionDid = 0x70066002u;
            const uint clickySpellMasterDid = 0x70066003u;
            const uint itemTimer1 = 0x1000A001u;   // float on character
            const uint masterTimer2 = 0x1000A002u; // double on character
            const uint baseTimer3 = 0x1000A003u;   // int on character
            mock.WeenieProps[clickyItemDid] = new MockWeenieProps
            {
                Name = "Clicky of Shield",
                UsageActionDid = clickyActionDid,
                CooldownTimer1 = 0x1000BAD1u, // MUST be overridden by Item Action (0x10001AE9)!
                CooldownTimer2 = 0x1000BAD2u, // MUST be overridden by Item Action's Spell_Master!
                CooldownTimer3 = baseTimer3,  // Fallback from Base since neither Action nor Spell_Master sets Timer3!
                SpellMetamagicFlags = 0xB1,
                IsActive = true
            };
            mock.WeenieProps[clickyActionDid] = new MockWeenieProps
            {
                Name = "Clicky Shield Action",
                SpellMasterDid = clickySpellMasterDid,
                CooldownTimer1 = itemTimer1,  // Wins Timer1!
                CooldownDuration1 = 30.0,     // KnownCooldownSeconds MUST NOT block readiness when server timers are ready!
                IsActive = true
            };
            mock.WeenieProps[clickySpellMasterDid] = new MockWeenieProps
            {
                Name = "Shield Master",
                CooldownTimer1 = 0x1000BAD3u, // Loses to Item Action's Timer1!
                CooldownTimer2 = masterTimer2 // Wins Timer2!
            };

            object clickyMeta = resolveMeta.Invoke(engine, [clickyItemDid])!;
            uint[] clickyTimers = (uint[])clickyMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(clickyMeta)!;
            Assert(clickyTimers.Length == 3 && clickyTimers[0] == itemTimer1 && clickyTimers[1] == masterTimer2 && clickyTimers[2] == baseTimer3,
                $"Precedence Item->ItemSpellMaster->Base must resolve [0x{itemTimer1:X}, 0x{masterTimer2:X}, 0x{baseTimer3:X}], got [{string.Join(", ", clickyTimers.Select(x => $"0x{x:X}"))}]");

            // Place item clicky on Bar 1 Slot 5 (bar=0, slot=4) with ShortcutType=2 & non-zero ItemIid!
            mock.HotbarSlots.RemoveAll(s => s.Bar == 0u && s.Slot == 4u);
            mock.HotbarSlots.Add(new MockHotbarSlot
            {
                Bar = 0u,
                Slot = 4u,
                ShortcutType = 2u,
                ReferenceDid = clickyItemDid,
                ItemIid = 0x99998888UL,
                MetamagicsOn = 0x0000,
                MetamagicsOff = 0x0000
            });
            await mock.RaiseHotbarChangeAsync(0u, 4u);

            // Configure 3 buffs: clicky on Bar 1 Slot 5 (Enabled, ExtendMode=AlwaysOn to prove ItemIid!=0 NEVER calls SetHotbarShortcut!),
            // disabled buff with timer (to prove Section 2 hydrates disabled cast-configured buffs too!),
            // and empty hotbar slot Bar 2 Slot 10 (unmapped -> CooldownUnreadable!).
            const uint disabledSpellDid = 0x70066010u;
            const uint disabledTimer1 = 0x1000A010u;
            mock.WeenieProps[disabledSpellDid] = new MockWeenieProps
            {
                Name = "Disabled Heroism",
                IsActive = true,
                CooldownTimer1 = disabledTimer1
            };
            object sCd = readSettings.Invoke(engine, null)!;
            Array cdBuffs = Array.CreateInstance(buffDefType, 3);
            cdBuffs.SetValue(MakeBuff("clicky-shield", "Clicky of Shield", 0, 1, 5, 0u, extendMode: 1), 0);
            object disabledDef = Activator.CreateInstance(buffDefType, ["disabled-hero", "Disabled Heroism", Enum.ToObject(buffCatType, 1), 0, 0, disabledSpellDid, null, 0.0, 0.0, false, 0.0, extStd])!;
            cdBuffs.SetValue(disabledDef, 1);
            cdBuffs.SetValue(MakeBuff("empty-slot", "Empty Slot", 0, 2, 10, 0u), 2);
            settingsType.GetProperty("Buffs")!.SetValue(sCd, cdBuffs);
            settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sCd, 0.0);
            settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sCd, 0.0);
            saveSettings.Invoke(engine, [sCd]);

            // Section 2 + 3: Hydrate float (itemTimer1), double (masterTimer2), and int (baseTimer3) in server time!
            mock.ServerTimestamp = 10000.0;
            mock.EntityDoubleProps.Clear();
            mock.EntityFloatProps.Clear();
            mock.EntityInt32Props.Clear();
            mock.EntityCorruptTimerProps.Clear();
            mock.EntityInt32Props[FeatMetamagicExtendPropId] = 1;
            mock.EntityFloatProps[itemTimer1] = 10005.0f;    // +5s (float)
            mock.EntityDoubleProps[masterTimer2] = 10012.5;  // +12.5s (double -> max!)
            mock.EntityInt32Props[baseTimer3] = 10008;       // +8s (int)
            mock.HydrationHistory.Clear();
            clockOffsetProp.SetValue(engine, 300.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            // Verify Section 2 hydrated BOTH enabled clicky timers AND disabled buff timer!
            uint[] hydratedAll = mock.HydrationHistory.Last();
            Assert(hydratedAll.Contains(itemTimer1) && hydratedAll.Contains(masterTimer2) && hydratedAll.Contains(baseTimer3),
                "Wave 2 must hydrate all 3 resolved timers for Item hotbar shortcut (ShortcutType==2, ItemIid!=0)");
            Assert(hydratedAll.Contains(disabledTimer1),
                "Section 2: Wave 2 must hydrate timers of disabled cast-configured buffs too");

            object snapCd = getHud.Invoke(engine, null)!;
            object clickySt = GetStatusById(snapCd, "clicky-shield");
            Assert(clickySt.GetType().GetProperty("Readiness")!.GetValue(clickySt)!.ToString() == "OnCooldown",
                "Item clicky with float/double/int future timers must be OnCooldown");
            double clickyRem = (double)clickySt.GetType().GetProperty("CooldownRemainingSeconds")!.GetValue(clickySt)!;
            Assert(Math.Abs(clickyRem - 12.5) < 0.2, $"max(5.0f, 12.5d, 8i) must be ~12.5s, got {clickyRem}");

            // Empty/unmapped hotbar slot MUST be CooldownUnreadable (never Ready!)
            object emptySt = GetStatusById(snapCd, "empty-slot");
            Assert(emptySt.GetType().GetProperty("Readiness")!.GetValue(emptySt)!.ToString() == "CooldownUnreadable",
                "Unmapped hotbar slot must be CooldownUnreadable, never Ready");

            // CastBuffById refuses when OnCooldown AND refuses when CooldownUnreadable!
            mock.HotbarInvokes.Clear();
            object castOnCd = castById.Invoke(engine, ["clicky-shield"])!;
            Assert(!(bool)castOnCd.GetType().GetField("Item1")!.GetValue(castOnCd)!, "CastBuffById must refuse when OnCooldown");
            object castUnreadable = castById.Invoke(engine, ["empty-slot"])!;
            Assert(!(bool)castUnreadable.GetType().GetField("Item1")!.GetValue(castUnreadable)!, "CastBuffById must refuse when CooldownUnreadable");
            Assert(mock.HotbarInvokes.Count == 0, "Refused CastBuffById must dispatch 0 hotbar invokes");

            // CastBuffById SUCCEEDS on hydrated disabled cast-configured buff (disabledTimer1 is NotOnCharacter after hydration -> Ready!)
            mock.ActionInvokes.Clear();
            object castDisabledOk = castById.Invoke(engine, ["disabled-hero"])!;
            Assert((bool)castDisabledOk.GetType().GetField("Item1")!.GetValue(castDisabledOk)!,
                "Manual CastBuffById succeeds on disabled cast-configured buff once hydrated as NotOnCharacter");

            // Corrupt non-numeric property on timer slot -> ReadFailed -> CooldownUnreadable!
            mock.EntityFloatProps.Clear();
            mock.EntityDoubleProps.Clear();
            mock.EntityInt32Props.Remove(baseTimer3);
            mock.EntityCorruptTimerProps.Add(itemTimer1);
            clockOffsetProp.SetValue(engine, 305.0);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield").GetType().GetProperty("Readiness")!.GetValue(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield"))!.ToString() == "CooldownUnreadable",
                "Corrupt/non-numeric timer property must mark CooldownUnreadable, never Ready");

            // Failed UpdateProperties hydration -> ReadFailed -> CooldownUnreadable!
            mock.EntityCorruptTimerProps.Clear();
            mock.FailNextHydration = true;
            clockOffsetProp.SetValue(engine, 306.0);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield").GetType().GetProperty("Readiness")!.GetValue(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield"))!.ToString() == "CooldownUnreadable",
                "Failed UpdateProperties hydration must mark CooldownUnreadable, never Ready");

            // All 3 timers expired/NotOnCharacter after successful hydration -> Ready! CastBuffById succeeds AND NEVER calls SetHotbarShortcut on ItemIid!=0!
            mock.ServerTimestamp = 10020.0;
            mock.EntityFloatProps[itemTimer1] = 10020.04f; // <= 0.05s epsilon -> ready!
            mock.SetHotbarShortcutCalls.Clear();
            mock.HotbarInvokes.Clear();
            clockOffsetProp.SetValue(engine, 307.0);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield").GetType().GetProperty("Readiness")!.GetValue(GetStatusById(getHud.Invoke(engine, null)!, "clicky-shield"))!.ToString() == "Ready",
                "Timer within <= 0.05s epsilon + NotOnCharacter evaluates Ready");
            object castClickyOk = castById.Invoke(engine, ["clicky-shield"])!;
            Assert((bool)castClickyOk.GetType().GetField("Item1")!.GetValue(castClickyOk)!, "CastBuffById succeeds on Ready item clicky");
            Assert(mock.SetHotbarShortcutCalls.Count == 0,
                "Extend SetHotbarShortcut must NEVER be called on Item hotbar shortcuts (ItemIid != 0)");

            // Section 4: Priority re-evaluation on retry end-to-end through Dh5BuffEngine!
            // Restore Core Death Ward (Bar 1 Slot 1) + Optional Haste (direct ActionDid)
            object sPrio = readSettings.Invoke(engine, null)!;
            Array prioArr = Array.CreateInstance(buffDefType, 2);
            prioArr.SetValue(MakeBuff("death-ward", "Death Ward", 0, 1, 1, 0u), 0);
            prioArr.SetValue(MakeBuff("haste", "Haste", 1, 0, 0, hasteActionDid), 1);
            settingsType.GetProperty("Buffs")!.SetValue(sPrio, prioArr);
            settingsType.GetProperty("CastRetryIntervalSeconds")!.SetValue(sPrio, 0.5);
            settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sPrio, 0.0);
            settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sPrio, 0.0);
            saveSettings.Invoke(engine, [sPrio]);

            mock.EntityFloatProps.Clear();
            mock.EntityDoubleProps.Clear();
            clockOffsetProp.SetValue(engine, 320.0);
            await mock.RaiseEffectExpressAsync(101, 0x55000001, 300f, "Death Ward"); // Core active!
            await (Task)tickOnce.Invoke(engine, null)!;

            mock.HotbarInvokes.Clear();
            mock.ActionInvokes.Clear();
            await mock.InvokeChatCommandAsync("bb", "castall"); // Starts by attempting Optional Haste at t=320.0 (unconfirmed!)
            Assert(mock.ActionInvokes.Count == 1 && mock.ActionInvokes[0].ActionDid == hasteActionDid,
                "CastAll starts with Missing Optional Haste while Core Death Ward is active");

            // At t=320.15 (inside Haste's 0.5s retry delay!), Core Death Ward expires via OnEffectSuppress!
            clockOffsetProp.SetValue(engine, 320.15);
            await mock.RaiseEffectSuppressAsync(101);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 1 && mock.HotbarInvokes[0].Bar == 0u && mock.HotbarInvokes[0].Slot == 0u,
                "Priority re-evaluation: Core Death Ward expiring mid-retry of Optional Haste must cast IMMEDIATELY on the next tick without waiting on Haste's retry delay!");
            await mock.InvokeChatCommandAsync("bb", "stop");

            // Restore Ori's 4 buffs for Section L/M
            mock.HotbarSlots.RemoveAll(s => s.Bar == 0u && s.Slot == 4u);
            await mock.RaiseHotbarChangeAsync(0u, 4u);
            object sRestoreAfterK5 = readSettings.Invoke(engine, null)!;
            settingsType.GetProperty("Buffs")!.SetValue(sRestoreAfterK5, buffArr);
            saveSettings.Invoke(engine, [sRestoreAfterK5]);
            clockOffsetProp.SetValue(engine, 325.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            Pass("v1.2.0 DH 5 Cooldown Spec (Sections 1-5): IUInt32Property watch-out, Item->SpellMaster->Base precedence, float/double/int server timers, 3-way ReadFailed/CD?, CastBuffById gate & priority retry");
        }

        // --- K6. v1.2.1: Live Active-Buff Expiration Math, Alchemist Recipe 0x100011AF -> 0x10000A8D Chain & Startup Seed Retry ---
        {
            const uint recipeGlcDid = 0x70033522u;
            const uint spellGlcDid = 0x70032B5Cu;
            const uint masterGlcDid = 0x70032B7Du;
            const int ghEffectDid = 1879049697; // 0x700005E1 Greater Heroism
            const int permEffectDid = 0x70009911;

            mock.WeenieProps[recipeGlcDid] = new MockWeenieProps
            {
                Name = "Alchemical Recipe: Greater Liquid Courage",
                SpellDid = spellGlcDid,
                IsActive = true
            };
            mock.WeenieProps[spellGlcDid] = new MockWeenieProps
            {
                Name = "Greater Liquid Courage",
                SpellMasterDid = masterGlcDid,
                IsActive = true
            };
            mock.WeenieProps[masterGlcDid] = new MockWeenieProps
            {
                Name = "Greater Liquid Courage Master",
                GrantedEffectDids = [ghEffectDid, 1879052055, 1879072774]
            };
            mock.WeenieProps[unchecked((uint)ghEffectDid)] = new MockWeenieProps
            {
                EffectName = "Greater Heroism"
            };
            mock.WeenieProps[unchecked((uint)permEffectDid)] = new MockWeenieProps
            {
                EffectName = "True Seeing"
            };

            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 0, ShortcutType = 2, ReferenceDid = recipeGlcDid });
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 1, ShortcutType = 2, ReferenceDid = 0x70009912u });
            await mock.RaiseHotbarChangeAsync(1u, 0u);

            object sV121 = readSettings.Invoke(engine, null)!;
            Array v121Buffs = Array.CreateInstance(buffDefType, 2);
            // Hotbar buff with ActionDid = 0 and EffectDids = []!
            v121Buffs.SetValue(MakeBuff("glc", "Greater Liquid Courage", 0, 2, 1, 0u), 0);
            v121Buffs.SetValue(MakeBuff("true-seeing", "True Seeing", 0, 2, 2, 0u), 1);
            settingsType.GetProperty("Buffs")!.SetValue(sV121, v121Buffs);
            settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sV121, 0.0);
            settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sV121, 0.0);
            saveSettings.Invoke(engine, [sV121]);

            // 1. ServerTimestamp = 500_000.0 + OnEffectExpress(ApplicationTimestamp = 120.5, Duration = 360f)
            //    MUST produce ~360s remaining (Active), NEVER 0.0s (Missing), AND match Greater Liquid Courage -> Greater Heroism!
            double prevServerTs = mock.ServerTimestamp;
            mock.ServerTimestamp = 500_000.0;
            clockOffsetProp.SetValue(engine, 350.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            await mock.RaiseEffectExpressAsync(
                effectId: 9101,
                effectDid: ghEffectDid,
                duration: 360f,
                name: "Greater Heroism",
                applicationTimestamp: 120.5);
            await (Task)tickOnce.Invoke(engine, null)!;

            object stGlc = GetStatusById(getHud.Invoke(engine, null)!, "glc");
            Assert(stGlc.GetType().GetProperty("State")!.GetValue(stGlc)!.ToString() == "Active",
                "Greater Liquid Courage must match active Greater Heroism via 0x100011AF -> 0x100011CB -> 0x10000A8D and NOT zero out from ServerTimestamp");
            double? remGlc = (double?)stGlc.GetType().GetProperty("RemainingSeconds")!.GetValue(stGlc);
            Assert(remGlc.HasValue && remGlc.Value > 350.0 && remGlc.Value <= 360.5,
                $"Expected ~360s remaining with AppTs=120.5 and ServerTs=500000, got {remGlc}");

            // Cast All must cast 0 times for Greater Liquid Courage (already Active!)
            mock.HotbarInvokes.Clear();
            await mock.RaiseEffectExpressAsync(
                effectId: 9102,
                effectDid: permEffectDid,
                duration: -1f,
                name: "True Seeing",
                applicationTimestamp: 50.0);
            object stPerm = GetStatusById(getHud.Invoke(engine, null)!, "true-seeing");
            Assert(stPerm.GetType().GetProperty("State")!.GetValue(stPerm)!.ToString() == "Active",
                "Duration=-1f must mark effect Active");
            Assert((bool)stPerm.GetType().GetProperty("IsPermanent")!.GetValue(stPerm)!,
                "Duration=-1f must mark IsPermanent == true");

            await mock.InvokeChatCommandAsync("bb", "castall");
            Assert(mock.HotbarInvokes.Count == 0,
                $"Active recipe buff + permanent buff must trigger 0 recasts (got {mock.HotbarInvokes.Count})");

            // 2. Negative ApplicationTimestamp (-40.0) on zone-in + Duration=360f -> ~320s remaining (Active)!
            await mock.RaiseEffectExpressAsync(
                effectId: 9101,
                effectDid: ghEffectDid,
                duration: 360f,
                name: "Greater Heroism",
                applicationTimestamp: -40.0);
            object stZoneIn = GetStatusById(getHud.Invoke(engine, null)!, "glc");
            double? remZoneIn = (double?)stZoneIn.GetType().GetProperty("RemainingSeconds")!.GetValue(stZoneIn);
            Assert(stZoneIn.GetType().GetProperty("State")!.GetValue(stZoneIn)!.ToString() == "Active",
                "Zone-in negative AppTs=-40 + Dur=360 must stay Active");
            Assert(remZoneIn.HasValue && remZoneIn.Value > 314.0 && remZoneIn.Value <= 320.5,
                $"Zone-in negative AppTs=-40 + Dur=360 must produce ~320s remaining, got {remZoneIn}");

            // Cleanup & restore Ori's buffs and ServerTimestamp
            await mock.RaiseEffectSuppressAsync(9101);
            await mock.RaiseEffectSuppressAsync(9102);
            mock.ServerTimestamp = prevServerTs;
            mock.HotbarSlots.RemoveAll(s => s.Bar == 1u && (s.Slot == 0u || s.Slot == 1u));
            await mock.RaiseHotbarChangeAsync(1u, 0u);
            object sRestoreAfterK6 = readSettings.Invoke(engine, null)!;
            settingsType.GetProperty("Buffs")!.SetValue(sRestoreAfterK6, buffArr);
            saveSettings.Invoke(engine, [sRestoreAfterK6]);
            clockOffsetProp.SetValue(engine, 360.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            Pass("v1.2.1 DH 5 active-buff expiration math (AppTs=120.5/ServerTs=500k, zone-in AppTs=-40, Dur=-1f permanent) & Alchemist recipe 0x100011AF->0x100011CB->0x10000A8D matching (0 recasts)");
        }

        // --- K7. v1.2.1 Proactive .dat Audit: SLA/Wrapper Links (0x1000354D/0x100087D6/0x10001809), Execution/Use Effects (0x10001D75/0x10000A1C), Toggle Protection (0x10001D47), ICharacter Spell Fallback & IsHarmful Guard ---
        {
            // 1a. Active Death Ward SLA keeps outer ActionDid/SpCost/Timer1 while harvesting GrantedEffectDids & SupportsExtend from GrantedSpell
            const uint dwSlaDid = 0x70030993u;
            const uint dwBaseSpellDid = 0x7000C7A4u;
            const int dwGrantedEffDid = 0x70007777;
            const uint dwSlaTimer1 = 0x1000B5A3u;
            const uint dwSpellTimer1 = 0x10009999u;
            mock.WeenieProps[dwSlaDid] = new MockWeenieProps
            {
                Name = "Death Ward (SLA)",
                IsActive = true,
                SpCost = 8,
                CooldownTimer1 = dwSlaTimer1,
                GrantedSpellDid = dwBaseSpellDid
            };
            mock.WeenieProps[dwBaseSpellDid] = new MockWeenieProps
            {
                Name = "Death Ward",
                IsActive = true,
                SpCost = 25,
                CooldownTimer1 = dwSpellTimer1,
                SpellMetamagicFlags = 0x1L,
                GrantedEffectDids = [dwGrantedEffDid]
            };

            object dwSlaMeta = resolveMeta.Invoke(engine, [dwSlaDid])!;
            Assert((uint)dwSlaMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(dwSlaMeta)! == dwSlaDid,
                "Active SLA must preserve outer Feat ActionDid (0x70030993)");
            Assert((int)dwSlaMeta.GetType().GetProperty("SpCost")!.GetValue(dwSlaMeta)! == 8,
                "Active SLA must preserve its SLA SpCost (8, not base spell's 25)");
            uint[] slaTimers = (uint[])dwSlaMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(dwSlaMeta)!;
            Assert(slaTimers.Length >= 1 && slaTimers[0] == dwSlaTimer1,
                "Active SLA must preserve its primary SLA Timer1 (0x1000B5A3)");
            Assert((bool?)dwSlaMeta.GetType().GetProperty("SupportsExtend")!.GetValue(dwSlaMeta) == true,
                "Active SLA must harvest SupportsExtend from GrantedSpell");
            int[]? slaEffs = (int[]?)dwSlaMeta.GetType().GetProperty("GrantedEffectDids")!.GetValue(dwSlaMeta);
            Assert(slaEffs is not null && slaEffs.Contains(dwGrantedEffDid),
                "Active SLA must harvest GrantedEffectDids from GrantedSpell (0x1000354D)");

            // 1b. Inactive wrappers promote Feat_BaseFeat (0x10001809) & Feat_GrantedSpells_Array (0x100087D6) + ExecutionEffects (0x10001D75) + ToggleProp (0x10001D47)
            const uint sdRank2Did = 0x70020444u;
            const uint sdBaseDid = 0x70020440u;
            const uint sdToggleProp = 0x100088F9u;
            const int sdExecEffDid = 0x700204EB;
            mock.WeenieProps[sdRank2Did] = new MockWeenieProps
            {
                Name = "Sacred Defense",
                IsActive = false,
                FeatBaseFeatDid = sdBaseDid
            };
            mock.WeenieProps[sdBaseDid] = new MockWeenieProps
            {
                Name = "Sacred Defense",
                IsActive = true,
                IsToggle = true,
                TogglePropertyName = sdToggleProp,
                ExecutionEffectDids = [sdExecEffDid]
            };
            object sdMeta = resolveMeta.Invoke(engine, [sdRank2Did])!;
            Assert((uint)sdMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(sdMeta)! == sdBaseDid,
                "Inactive Rank 2 wrapper must promote Feat_BaseFeat (0x10001809) to ResolvedActionDid");
            Assert((uint?)sdMeta.GetType().GetProperty("TogglePropertyId")!.GetValue(sdMeta) == sdToggleProp,
                "Sacred Defense must extract TogglePropertyId (0x10001D47)");
            int[]? sdEffs = (int[]?)sdMeta.GetType().GetProperty("GrantedEffectDids")!.GetValue(sdMeta);
            Assert(sdEffs is not null && sdEffs.Contains(sdExecEffDid),
                "Sacred Defense must extract ExecutionEffectDids (0x10001D75)");

            const uint blurWrapperDid = 0x70020A6Cu;
            const uint blurSlaSpellDid = 0x70020AADu;
            const int blurEffDid = 0x70020AAE;
            mock.WeenieProps[blurWrapperDid] = new MockWeenieProps
            {
                Name = "Blur (SLA)",
                IsActive = false,
                GrantedSpellsArrayDids = [blurSlaSpellDid]
            };
            mock.WeenieProps[blurSlaSpellDid] = new MockWeenieProps
            {
                Name = "Blur",
                IsActive = true,
                UseEffectDids = [blurEffDid]
            };
            object blurMeta = resolveMeta.Invoke(engine, [blurWrapperDid])!;
            Assert((uint)blurMeta.GetType().GetProperty("ResolvedActionDid")!.GetValue(blurMeta)! == blurSlaSpellDid,
                "Inactive GrantedSpells_Array wrapper must promote granted spell to ResolvedActionDid");
            int[]? blurEffs = (int[]?)blurMeta.GetType().GetProperty("GrantedEffectDids")!.GetValue(blurMeta);
            Assert(blurEffs is not null && blurEffs.Contains(blurEffDid),
                "Effect_OnUseEffects (0x10000A1C) must be harvested into GrantedEffectDids");

            // Metamagic toggle (FeatMetamagicFlags != 0) must NOT set TogglePropertyId
            const uint mmToggleDid = 0x70020BB1u;
            mock.WeenieProps[mmToggleDid] = new MockWeenieProps
            {
                Name = "Quicken Spell",
                IsActive = true,
                IsToggle = true,
                FeatMetamagicFlags = 0x2L,
                TogglePropertyName = 0x10009990u
            };
            object mmMeta = resolveMeta.Invoke(engine, [mmToggleDid])!;
            Assert(mmMeta.GetType().GetProperty("TogglePropertyId")!.GetValue(mmMeta) is null,
                "Metamagic toggle (FeatMetamagicFlags != 0) must not be treated as a buff TogglePropertyId");

            // 3. End-to-end Toggle Protection: Sacred Defense ON on selfEntity -> Active (Permanent) & 0 recasts even with 0 active effects!
            object sToggle = readSettings.Invoke(engine, null)!;
            Array toggleBuffs = Array.CreateInstance(buffDefType, 1);
            toggleBuffs.SetValue(MakeBuff("sacred-defense", "Sacred Defense", 0, 0, 0, sdRank2Did), 0);
            settingsType.GetProperty("Buffs")!.SetValue(sToggle, toggleBuffs);
            saveSettings.Invoke(engine, [sToggle]);

            mock.EntityInt32Props[sdToggleProp] = 1;
            mock.ActionInvokes.Clear();
            clockOffsetProp.SetValue(engine, 370.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            object stSdOn = GetStatusById(getHud.Invoke(engine, null)!, "sacred-defense");
            Assert(stSdOn.GetType().GetProperty("State")!.GetValue(stSdOn)!.ToString() == "Active",
                "Active toggle (0x10001D47 != 0 on selfEntity) must mark Sacred Defense Active");
            Assert((bool)stSdOn.GetType().GetProperty("IsPermanent")!.GetValue(stSdOn)!,
                "Active toggle must be marked IsPermanent");
            await mock.InvokeChatCommandAsync("bb", "castall");
            Assert(mock.ActionInvokes.Count == 0,
                "Active toggle must NEVER be recast/toggled OFF by Cast All");

            mock.EntityInt32Props[sdToggleProp] = 0;
            // Also express an instantaneous one-shot sub-effect (0x10000A46 Effect_IsInstantaneous == 1, e.g. 'Remove Rage Effects' 0x70011101)
            // with Duration=null: it MUST NOT latch as a fake permanent active buff when the stance is OFF!
            const int instantDispelEffDid = 0x70011101;
            mock.WeenieProps[unchecked((uint)instantDispelEffDid)] = new MockWeenieProps
            {
                EffectName = "Remove Rage Effects",
                EffectIsInstantaneous = true
            };
            mock.WeenieProps[sdBaseDid].ExecutionEffectDids = [sdExecEffDid, instantDispelEffDid];
            await mock.RaiseEffectExpressAsync(9199, instantDispelEffDid, duration: null, name: "Remove Rage Effects");

            clockOffsetProp.SetValue(engine, 371.0);
            await (Task)tickOnce.Invoke(engine, null)!;
            object stSdOff = GetStatusById(getHud.Invoke(engine, null)!, "sacred-defense");
            Assert(stSdOff.GetType().GetProperty("State")!.GetValue(stSdOff)!.ToString() == "Missing",
                "Inactive toggle (0x10001D47 == 0) + instantaneous 0x10000A46 sub-effect must stay Missing (never latch as Permanent!)");
            mock.EntityInt32Props.Remove(sdToggleProp);

            // Multi-selector Spell_Choice_Array (0x10002CB2, e.g. Resist Energy 0x70005E2B -> 0x100011AD -> 0x10002CB2 -> choice -> Spell_Master -> 0x10000A8D)
            const uint reMasterDid = 0x70005E2Bu;
            const uint reSelectorDid = 0x70006518u;
            const uint reChoiceAcidDid = 0x70000300u;
            const uint reChoiceAcidSmDid = 0x70000686u;
            const int reAcidEffDid = 0x700002CB;
            mock.WeenieProps[reMasterDid] = new MockWeenieProps
            {
                Name = "Resist Energy",
                IsActive = true,
                SpellArrayDids = [reSelectorDid]
            };
            mock.WeenieProps[reSelectorDid] = new MockWeenieProps
            {
                SpellMasterDid = reMasterDid,
                SpellChoiceArrayDids = [reChoiceAcidDid]
            };
            mock.WeenieProps[reChoiceAcidDid] = new MockWeenieProps
            {
                Name = "Resist Energy: Acid",
                IsActive = true,
                SpellMasterDid = reChoiceAcidSmDid
            };
            mock.WeenieProps[reChoiceAcidSmDid] = new MockWeenieProps
            {
                GrantedEffectDids = [reAcidEffDid]
            };
            object reMeta = resolveMeta.Invoke(engine, [reMasterDid])!;
            int[]? reEffs = (int[]?)reMeta.GetType().GetProperty("GrantedEffectDids")!.GetValue(reMeta);
            Assert(reEffs is not null && reEffs.Contains(reAcidEffDid),
                "Multi-selector spell (0x100011AD -> 0x10002CB2 Spell_Choice_Array) must harvest choice GrantedEffectDids");

            // 4. ICharacter.Properties Spellbook fallback + Name_Qualified (0x100018AA) + IsHarmful guard on active spells
            const uint buildFallbackSpellDid = 0x70044111u;
            mock.WeenieProps[buildFallbackSpellDid] = new MockWeenieProps
            {
                QualifiedName = "Shield of Faith",
                IsActive = true,
                EffectIsHarmful = true // Stray Effect_IsHarmful on an active spell must NOT mark it harmful!
            };
            var savedPrepared = mock.PreparedSpells.ToList();
            var savedKnown = mock.KnownSpells.ToList();
            mock.PreparedSpells.Clear();
            mock.KnownSpells.Clear();
            mock.CharacterBuildSpellDids.Add(buildFallbackSpellDid);

            MethodInfo scanBuildMethod = engineType.GetMethod("ScanBuildAbilitiesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Task scanTask = (Task)scanBuildMethod.Invoke(engine, null)!;
            await scanTask;
            Array scannedFallback = (Array)scanTask.GetType().GetProperty("Result")!.GetValue(scanTask)!;
            object? foundSpell = scannedFallback.Cast<object>().FirstOrDefault(e =>
                (uint)e.GetType().GetProperty("ActionDid")!.GetValue(e)! == buildFallbackSpellDid);
            Assert(foundSpell is not null, "ICharacter.Properties spellbook fallback must discover spells when GetSpellbooks() is empty");
            Assert((string)foundSpell!.GetType().GetProperty("Name")!.GetValue(foundSpell)! == "Shield of Faith",
                "TryExtractWeenieName must read Name_Qualified (0x100018AA) via IStringInfoProperty.Text");
            Assert(!(bool)foundSpell.GetType().GetProperty("IsHarmful")!.GetValue(foundSpell)!,
                "Stray Effect_IsHarmful (0x10000A49) on an active spell (IsActive=true) must NOT classify it as IsHarmful");

            // Restore Ori's spellbooks & buffs
            mock.CharacterBuildSpellDids.Clear();
            mock.PreparedSpells.AddRange(savedPrepared);
            mock.KnownSpells.AddRange(savedKnown);
            object sRestoreAfterK7 = readSettings.Invoke(engine, null)!;
            settingsType.GetProperty("Buffs")!.SetValue(sRestoreAfterK7, buffArr);
            saveSettings.Invoke(engine, [sRestoreAfterK7]);
            clockOffsetProp.SetValue(engine, 375.0);
            await (Task)tickOnce.Invoke(engine, null)!;

            Pass("v1.2.1 DH 5 proactive .dat audit: SLA/wrapper hops (0x1000354D/0x100087D6/0x10001809), Execution/Use effects (0x10001D75/0x10000A1C), Toggle protection (0x10001D47), ICharacter spell fallback & IsHarmful guard");
        }

        // --- L. Chat Commands (/bb & /buffbot) + RadialRing 0.000 px Jitter ---
        mock.ChatMessages.Clear();
        await mock.InvokeChatCommandAsync("bb", "status");
        await mock.InvokeChatCommandAsync("bb", "town off");
        Assert(!(bool)settingsType.GetProperty("SuppressInTown")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb town off must set SuppressInTown=false");
        await mock.InvokeChatCommandAsync("bb", "town on");
        Assert((bool)settingsType.GetProperty("SuppressInTown")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb town on must set SuppressInTown=true");
        await mock.InvokeChatCommandAsync("bb", "hud off");
        Assert(!(bool)settingsType.GetProperty("HudEnabled")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb hud off must set HudEnabled=false");
        await mock.InvokeChatCommandAsync("bb", "hud on");
        Assert((bool)settingsType.GetProperty("HudEnabled")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb hud on must set HudEnabled=true");
        await mock.InvokeChatCommandAsync("bb", "hud autohide on");
        Assert((bool)settingsType.GetProperty("AutoHideWhenAllActive")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb hud autohide on must set AutoHideWhenAllActive=true");
        await mock.InvokeChatCommandAsync("bb", "hud autohide off");
        Assert(!(bool)settingsType.GetProperty("AutoHideWhenAllActive")!.GetValue(readSettings.Invoke(engine, null)!)!, "/bb hud autohide off must set AutoHideWhenAllActive=false");
        await mock.InvokeChatCommandAsync("bb", "hud radial");
        Assert(settingsType.GetProperty("HudStyle")!.GetValue(readSettings.Invoke(engine, null)!)!.ToString() == "RadialRing", "/bb hud radial must switch to RadialRing");

        // Verify RadialRing HudPresentation.Compute maintains 0.000 px slot width jitter across transitions
        Type hudPresType = pluginAsm.GetType("VoK.BuffBot.HudPresentation")!;
        MethodInfo computeFrame = hudPresType.GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        object radialSettingsSnap = readSettings.Invoke(engine, null)!;
        double? radialBaselineW = null;
        foreach (double rem in new[] { 3599.0, 600.0, 59.9, 28.0, 12.0, 0.1 })
        {
            mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Duration = 3600f, Expiration = DateTime.UtcNow.AddSeconds(rem) };
            await mock.RaiseEffectExpressAsync(101, 0x55000001, (float)rem, "Death Ward");
            await (Task)tickOnce.Invoke(engine, null)!;
            object rf = computeFrame.Invoke(null, [getHud.Invoke(engine, null)!, radialSettingsSnap, false, false, 8.4, 4.6])!;
            Assert(rf.GetType().GetProperty("Style")!.GetValue(rf)!.ToString() == "RadialRing", "Computed frame Style must be RadialRing");
            double sw = (double)rf.GetType().GetProperty("CountdownSlotWidthPx")!.GetValue(rf)!;
            radialBaselineW ??= sw;
            Assert(Math.Abs(sw - radialBaselineW.Value) < 1e-9, $"RadialRing CountdownSlotWidthPx drifted at {rem}s: {sw} vs {radialBaselineW.Value}");
        }

        await mock.InvokeChatCommandAsync("bb", "hud strip");
        await mock.InvokeChatCommandAsync("bb", "theme cannith");
        await mock.InvokeChatCommandAsync("bb", "snooze");
        await mock.InvokeChatCommandAsync("bb", "snooze clear");
        await mock.InvokeChatCommandAsync("buffbot", "help");
        Assert(mock.ChatMessages.Count >= 12, $"Expected >= 12 chat responses, got {mock.ChatMessages.Count}");
        object afterCmds = readSettings.Invoke(engine, null)!;
        Assert(settingsType.GetProperty("Theme")!.GetValue(afterCmds)!.ToString() == "CannithArcane", "/bb theme cannith must switch theme");
        Assert(settingsType.GetProperty("HudStyle")!.GetValue(afterCmds)!.ToString() == "ChipStrip", "/bb hud strip must switch to ChipStrip");
        Pass("Chat commands (/bb & /buffbot: status, town on/off, hud on/off/radial/strip/autohide, theme, snooze, help) + RadialRing 0.000 px jitter");

        // --- M. Character-Swap (Direct CharA -> Blank CharB) & Logout Isolation ---
        int epochBeforeSwap = (int)sessionEpochProp.GetValue(engine)!;
        mock.CharacterId = 0x20000002UL;
        mock.EntityName = "";
        mock.FallbackCharacterName = ""; // Blank CharB name on first tick after swap!
        mock.EntityInt32Props[FeatMetamagicExtendPropId] = 0; // CharB does NOT have Extend Spell!
        mock.CharacterFeatDids.Clear();
        await (Task)tickOnce.Invoke(engine, null)!;

        int epochAfterSwap = (int)sessionEpochProp.GetValue(engine)!;
        Assert(epochAfterSwap > epochBeforeSwap, "Direct CharA -> blank CharB swap must increment SessionEpoch");
        Assert(!(bool)charHasExtendProp.GetValue(engine)!, "Swapping from Extend CharA to non-Extend CharB must reset CharacterHasExtend == false");
        Assert(activeCharKeyProp.GetValue(engine) is null, "Blank CharB swap must reload shared profile (null active char key)");
        Array buffsAfterBlankSwap = (Array)settingsType.GetProperty("Buffs")!.GetValue(readSettings.Invoke(engine, null)!)!;
        Assert(buffsAfterBlankSwap.Length == 0, "CharA's buffs must NOT bleed into blank CharB");
        Assert(File.Exists(Path.Combine(settingsFolder, "characters", "Khyber_Ori.json")), "CharA profile must be flushed to disk before swap");

        // Now CharB name resolves -> loads isolated Lyra profile
        mock.FallbackCharacterName = "Lyra";
        await (Task)tickOnce.Invoke(engine, null)!;
        Assert((string?)activeCharKeyProp.GetValue(engine) == "Khyber_Lyra", "CharB must load Khyber_Lyra profile");
        Assert(File.Exists(Path.Combine(settingsFolder, "characters", "Khyber_Lyra.json")), "CharB profile file created");

        // OnLogout fires -> clears _actionMetaCache, increments epoch, reloads shared profile
        int epochBeforeLogout = (int)sessionEpochProp.GetValue(engine)!;
        mock.CharacterId = 0UL;
        mock.EntityName = "";
        mock.FallbackCharacterName = "";
        await mock.RaiseLogoutAsync();
        Assert((int)sessionEpochProp.GetValue(engine)! > epochBeforeLogout, "OnLogout must increment SessionEpoch");
        Assert((int)metaCacheCountProp.GetValue(engine)! == 0, "OnLogout must clear _actionMetaCache");
        Assert(activeCharKeyProp.GetValue(engine) is null, "OnLogout must revert to shared profile");
        Pass("Character-swap (CharA -> blank CharB -> Lyra) & OnLogout profile/cache isolation");

        // --- M2. v1.2.1 Resilient Startup Effect Seeding (up to 3 checks spaced >= 1.0s while empty, then 0 calls) ---
        {
            mock.ActiveEffects.Clear();
            mock.CharacterId = 0x30000003UL;
            mock.EntityName = "Panther";
            mock.FallbackCharacterName = "Panther";
            int calls0 = mock.GetActiveEffectsCallCount;

            // Tick 1 at t=400.0: GetActiveEffects() returns empty (attempt 1)
            clockOffsetProp.SetValue(engine, 400.0);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.GetActiveEffectsCallCount == calls0 + 1, "Initial login tick runs startup seed #1");

            // Tick 2 at t=400.4 (< 1.0s): must NOT re-call GetActiveEffects()
            clockOffsetProp.SetValue(engine, 400.4);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.GetActiveEffectsCallCount == calls0 + 1, "Tick < 1.0s after empty seed must not retry yet");

            // Now late-streaming buff arrives in DH before attempt 2 at t=401.2 (>= 1.0s)!
            mock.ActiveEffects[9301] = new MockActiveEffect
            {
                EffectId = 9301,
                EffectDid = 0x55000001,
                Name = "Death Ward",
                Duration = 360f,
                Expiration = DateTime.UtcNow.AddSeconds(350)
            };
            clockOffsetProp.SetValue(engine, 401.2);
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.GetActiveEffectsCallCount == calls0 + 2, "Startup seed #2 runs after >= 1.0s when still empty and picks up late-streaming buff");

            // Subsequent ticks across +10s must make 0 further GetActiveEffects() calls!
            for (int i = 1; i <= 5; i++)
            {
                clockOffsetProp.SetValue(engine, 401.2 + i * 2.0);
                await (Task)tickOnce.Invoke(engine, null)!;
            }
            Assert(mock.GetActiveEffectsCallCount == calls0 + 2, "Once startup seed succeeds, 0 further GetActiveEffects() calls ever run");

            mock.CharacterId = 0UL;
            mock.EntityName = "";
            mock.FallbackCharacterName = "";
            await mock.RaiseLogoutAsync();
            Pass("v1.2.1 DH 5 resilient startup active-effect seeding (retries >= 1.0s while empty, then 0 calls)");
        }

        // --- M3. v1.3.0 Bug #1: False Instant OnHotbarUsage Rejection & Alchemist Bottle Cast-Windup Bridge ---
        {
            mock.CharacterId = 0x40000001UL;
            mock.EntityName = "Alchemix";
            mock.FallbackCharacterName = "Alchemix";
            mock.ServerTimestamp = 50000.0;
            mock.EntityDoubleProps.Clear();
            mock.EntityInt32Props.Clear();
            mock.ActiveEffects.Clear();
            mock.HotbarSlots.Clear();
            mock.HotbarInvokes.Clear();

            const uint bottle1Did = 0x70032B5Cu;
            const uint bottle2Did = 0x70032B5Du;
            const uint instantDid = 0x70032B5Eu;
            const uint bottle1Timer = 0x1000BEB8u;
            const uint bottle2Timer = 0x1000BEB9u;
            const uint instantTimer = 0x1000BEBAu;
            mock.WeenieProps[bottle1Did] = new MockWeenieProps { Name = "Greater Liquid Courage", IsActive = true, CooldownTimer1 = bottle1Timer, CooldownDuration1 = 6.0 };
            mock.WeenieProps[bottle2Did] = new MockWeenieProps { Name = "Augment Armor", IsActive = true, CooldownTimer1 = bottle2Timer, CooldownDuration1 = 6.0 };
            mock.WeenieProps[instantDid] = new MockWeenieProps { Name = "Instant Shield", IsActive = true, CooldownTimer1 = instantTimer, CooldownDuration1 = 3.0 };
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 0, ShortcutType = 1, ReferenceDid = bottle1Did });
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 1, ShortcutType = 1, ReferenceDid = bottle2Did });
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 0, Slot = 2, ShortcutType = 1, ReferenceDid = instantDid });

            clockOffsetProp.SetValue(engine, 500.0);
            await mock.RaiseHotbarChangeAsync(0, 0);
            await (Task)tickOnce.Invoke(engine, null)!;

            object sV130 = readSettings.Invoke(engine, null)!;
            settingsType.GetProperty("GlobalCooldownFloorSeconds")!.SetValue(sV130, 0.0);
            settingsType.GetProperty("CastAnimationDelaySeconds")!.SetValue(sV130, 0.0);
            settingsType.GetProperty("CastRetryIntervalSeconds")!.SetValue(sV130, 0.5);
            Array bottleBuffArr = Array.CreateInstance(buffDefType, 3);
            bottleBuffArr.SetValue(MakeBuff("b1-glc", "Greater Liquid Courage", 0, 1, 1, 0u, [0x66000001]), 0);
            bottleBuffArr.SetValue(MakeBuff("b2-aug", "Augment Armor", 0, 1, 2, 0u, [0x66000002]), 1);
            bottleBuffArr.SetValue(MakeBuff("b3-inst", "Instant Shield", 0, 1, 3, 0u, [0x66000003]), 2);
            settingsType.GetProperty("Buffs")!.SetValue(sV130, bottleBuffArr);
            saveSettings.Invoke(engine, [sV130]);

            await (Task)tickOnce.Invoke(engine, null)!;
            mock.HotbarInvokes.Clear();

            // Start CastAll -> Attempt #1 fires Slot 0 (Greater Liquid Courage)
            await mock.InvokeChatCommandAsync("bb", "castall");
            Assert(mock.HotbarInvokes.Count == 1 && mock.HotbarInvokes[0].Slot == 0u,
                $"Bug #1 test: CastAll attempt #1 must fire slot 0, got count={mock.HotbarInvokes.Count}");

            // Fire ONLY OnHotbarUsage(0, 0) while GCD=0, Delay=0 -> MUST NOT falsely confirm or advance to Slot 1!
            await mock.RaiseHotbarUsageAsync(0, 0, bottle1Did);
            clockOffsetProp.SetValue(engine, 500.15);
            mock.ServerTimestamp = 50000.15;
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 1,
                $"OnHotbarUsage alone must NOT falsely confirm or jump to Buff #2 when Delay=0/GCD=0, got count={mock.HotbarInvokes.Count}");

            // At +0.55s: still unconfirmed, so retry #2 fires Slot 0 again (no slot ping-pong!)
            clockOffsetProp.SetValue(engine, 500.55);
            mock.ServerTimestamp = 50000.55;
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 2 && mock.HotbarInvokes[1].Slot == 0u,
                $"Unconfirmed bottle #1 must retry slot 0 at +0.55s (no ping-pong), got slot={mock.HotbarInvokes[^1].Slot}");

            // Now OnRunScript fires at t=500.56 (bottle thrown! SpellCastStage=0, timer 0x1000BEB8 NOT active yet!)
            clockOffsetProp.SetValue(engine, 500.56);
            await mock.RaiseRunScriptAsync(mock.CharacterId);

            // At t=500.70 (+0.14s after throw): hydrated tick with SpellCastStage=0, GCD=0, 0x1000BEB8 absent -> bridge HOLDS before Buff #2!
            clockOffsetProp.SetValue(engine, 500.70);
            mock.ServerTimestamp = 50000.70;
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 2,
                $"Delayed bottle throw must hold cast-windup bridge at +0.14s (no mid-throw interrupt), got count={mock.HotbarInvokes.Count}");

            // At t=501.56 (+1.00s): bottle impacts -> effect lands & 0x1000BEB8 becomes active -> Buff #2 (Slot 1) fires cleanly!
            clockOffsetProp.SetValue(engine, 501.56);
            mock.ServerTimestamp = 50001.56;
            mock.EntityDoubleProps[bottle1Timer] = 50007.56;
            await mock.RaiseEffectExpressAsync(6601, 0x66000001, 300f, "Greater Liquid Courage");
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 3 && mock.HotbarInvokes[2].Slot == 1u,
                $"After bottle #1 lands/sets 0x1000BEB8 at +1.0s, Buff #2 (slot 1) fires cleanly, got count={mock.HotbarInvokes.Count}");

            // Instant skill test on Buff #2 -> Buff #3: OnRunScript at t=501.57, buff #2 lands at +0.10s (t=501.67) -> Buff #3 fires IMMEDIATELY (zero 1.25s floor!)
            clockOffsetProp.SetValue(engine, 501.57);
            await mock.RaiseRunScriptAsync(mock.CharacterId);
            clockOffsetProp.SetValue(engine, 501.67);
            mock.ServerTimestamp = 50001.67;
            await mock.RaiseEffectExpressAsync(6602, 0x66000002, 300f, "Augment Armor");
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HotbarInvokes.Count == 4 && mock.HotbarInvokes[3].Slot == 2u,
                $"Instant skill landing at +0.10s must release bridge immediately and fire Buff #3 (slot 2), got count={mock.HotbarInvokes.Count}");

            await mock.InvokeChatCommandAsync("bb", "stop");
            Pass("v1.3.0 Bug #1: OnHotbarUsage never falsely confirms, Alchemist bottle windup bridge holds mid-throw & instant 0.1s skill advances immediately");
        }

        // --- M4. v1.3.0 Bug #2: Hotbar Items, Scrolls, Potions, Wands & Clickies (ItemIid > 0, ReferenceDid == 0) ---
        {
            mock.EntityDoubleProps.Clear();
            mock.EntityInt32Props.Clear();
            mock.HotbarSlots.Clear();
            mock.ItemEntities.Clear();

            const ulong scrollItemIid = 0x8800000000000001UL;
            const ulong potionItemIid = 0x8800000000000002UL;
            const uint scrollWeenieDid = 0x70091001u;
            const uint scrollUsageActionDid = 0x70091002u;
            const uint scrollSpellMasterDid = 0x70091003u;
            const uint scrollTimer1 = 0x1000C101u;
            const uint potionWeenieDid = 0x70092001u;
            const uint potionUsageActionDid = 0x70092002u;
            const uint potionTimer1 = 0x1000C201u;

            mock.WeenieProps[scrollSpellMasterDid] = new MockWeenieProps
            {
                Name = "Heroes' Feast",
                IsActive = true,
                CooldownTimer1 = scrollTimer1,
                CooldownTimer2 = SpellGlobalCooldownTimerPropId,
                CooldownDuration1 = 3.0,
                GrantedEffectDids = [0x67000001]
            };
            mock.WeenieProps[scrollUsageActionDid] = new MockWeenieProps
            {
                Name = "Heroes' Feast",
                IsActive = true,
                SpellMasterDid = scrollSpellMasterDid
            };
            mock.WeenieProps[potionUsageActionDid] = new MockWeenieProps
            {
                Name = "Goldskin",
                IsActive = true,
                CooldownTimer1 = potionTimer1,
                CooldownDuration1 = 1.5,
                GrantedEffectDids = [0x67000002]
            };

            var scrollEntity = new MockItemEntity
            {
                ItemIid = scrollItemIid,
                WeenieId = scrollWeenieDid,
                WeenieName = "Scroll of Heroes' Feast",
                Name = "Scroll of Heroes' Feast",
                WeenieProps = new MockWeenieProps { Name = "Scroll of Heroes' Feast", UsageActionDid = scrollUsageActionDid },
                Int32Props = { [0x100018E4u] = 2, [0x100018ECu] = 5 } // Charges=2, MaxCharges=5
            };
            var potionEntity = new MockItemEntity
            {
                ItemIid = potionItemIid,
                WeenieId = potionWeenieDid,
                WeenieName = "Goldskin Potion",
                Name = "Goldskin Potion",
                WeenieProps = new MockWeenieProps { Name = "Goldskin Potion", UsageActionDid = potionUsageActionDid },
                Int32Props = { [0x10000026u] = 4 } // Inventory_Quantity=4
            };
            mock.ItemEntities[scrollItemIid] = scrollEntity;
            mock.ItemEntities[potionItemIid] = potionEntity;

            // Real DH 5 ShortcutType==2 hotbar item slots have ItemIid > 0 AND ReferenceDid == 0!
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 4, Slot = 3, ShortcutType = 2, ReferenceDid = 0u, ItemIid = scrollItemIid }); // Bar 5 Slot 4
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 4, Slot = 4, ShortcutType = 2, ReferenceDid = 0u, ItemIid = potionItemIid }); // Bar 5 Slot 5

            // ScanBuildAbilitiesAsync must resolve real item display names (NOT "Hotbar Item (B5S4)")!
            MethodInfo scanBuildMethod = engineType.GetMethod("ScanBuildAbilitiesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var scannedTask = (Task)scanBuildMethod.Invoke(engine, null)!;
            await scannedTask.ConfigureAwait(false);
            Array scannedEntries = (Array)scannedTask.GetType().GetProperty("Result")!.GetValue(scannedTask)!;
            var scannedNames = new List<string>();
            foreach (object entry in scannedEntries)
                scannedNames.Add((string)entry.GetType().GetProperty("Name")!.GetValue(entry)!);
            Assert(scannedNames.Contains("Scroll of Heroes' Feast"), "ScanBuildAbilitiesAsync must resolve 'Scroll of Heroes' Feast' from item entity");
            Assert(scannedNames.Contains("Goldskin Potion"), "ScanBuildAbilitiesAsync must resolve 'Goldskin Potion' from item entity");
            Assert(!scannedNames.Any(n => n.StartsWith("Hotbar Item (B5", StringComparison.Ordinal)),
                "ScanBuildAbilitiesAsync must NOT fall back to generic 'Hotbar Item (B5S4)' when item entity resolves");

            // Configure both hotbar item buffs with ActionDid=0 (pure hotbar slot binding)
            object sItems = readSettings.Invoke(engine, null)!;
            Array itemBuffArr = Array.CreateInstance(buffDefType, 2);
            itemBuffArr.SetValue(MakeBuff("scroll-hf", "Scroll of Heroes' Feast", 0, 5, 4, 0u, null), 0);
            itemBuffArr.SetValue(MakeBuff("goldskin-pot", "Goldskin Potion", 0, 5, 5, 0u, null), 1);
            settingsType.GetProperty("Buffs")!.SetValue(sItems, itemBuffArr);
            saveSettings.Invoke(engine, [sItems]);

            mock.HydrationHistory.Clear();
            clockOffsetProp.SetValue(engine, 520.0);
            mock.ServerTimestamp = 50020.0;
            mock.EntityDoubleProps[scrollTimer1] = 50028.0; // Scroll on 8s cooldown
            await (Task)tickOnce.Invoke(engine, null)!;

            // Wave 2 must hydrate resolved 0x10001AE9 -> 0x100011CB timers for both hotbar items!
            uint[] itemWave2 = mock.HydrationHistory[^1];
            Assert(itemWave2.Contains(scrollTimer1) && itemWave2.Contains(potionTimer1),
                "Wave 2 must hydrate 0x10001AE9->0x100011CB cooldown timers for ItemIid>0 ReferenceDid==0 hotbar items");
            Assert(scrollEntity.HydrationHistory.Count > 0 && scrollEntity.HydrationHistory[^1].Contains(0x100018E4u),
                "Item entity must be hydrated for Charges/MaxCharges/Inventory_Quantity");

            object snapItems1 = getHud.Invoke(engine, null)!;
            Assert(GetQueueItemReadinessName(GetQueueItemById(snapItems1, "scroll-hf")) == "OnCooldown",
                "Scroll hotbar item must detect server cooldown via resolved 0x10001AE9->0x100011CB timer");
            Assert(GetQueueItemReadinessName(GetQueueItemById(snapItems1, "goldskin-pot")) == "Ready",
                "Potion hotbar item with quantity=4 must be Ready");

            // Exhaust Charges (0) on scroll & Inventory_Quantity (0) on potion -> both report NoCharges!
            mock.EntityDoubleProps.Clear();
            scrollEntity.Int32Props[0x100018E4u] = 0;
            potionEntity.Int32Props[0x10000026u] = 0;
            clockOffsetProp.SetValue(engine, 521.0);
            mock.ServerTimestamp = 50021.0;
            await (Task)tickOnce.Invoke(engine, null)!;

            object snapItems2 = getHud.Invoke(engine, null)!;
            Assert(GetQueueItemReadinessName(GetQueueItemById(snapItems2, "scroll-hf")) == "NoCharges",
                "Hotbar item with Charges=0 must report NoCharges");
            Assert(GetQueueItemReadinessName(GetQueueItemById(snapItems2, "goldskin-pot")) == "NoCharges",
                "Hotbar stackable potion with Inventory_Quantity=0 must report NoCharges");

            // Equippable clickies & transient null entity & OnHotbarChange item replacement in same (Bar, Slot):
            // 1) Equippable eternal clicky with NO 0x10000026 and NO 0x100018E4 (even when MaxCharges=3!) -> Ready (charges == null, NEVER NoCharges!)
            // 2) Stackable potion where Charges=0, MaxCharges=0, Inventory_Quantity=5 -> Ready (charges == 5, NEVER NoCharges!)
            // 3) Transient null from GetEntityAsync(itemIid) on tick 1 -> NOT negative-cached; resolves DID & charges on tick 2!
            // 4) Replacing exhausted scroll in (Bar 5, Slot 4) with charged clicky via OnHotbarChange -> updates DID & Ready!
            const ulong eternalClickyIid = 0x8800000000000003UL;
            const ulong transientClickyIid = 0x8800000000000004UL;
            const uint clickyUsageDid = 0x70093001u;
            const uint clickyTimer1 = 0x1000C301u;
            mock.WeenieProps[clickyUsageDid] = new MockWeenieProps
            {
                Name = "Cloak of Displacement",
                IsActive = true,
                CooldownTimer1 = clickyTimer1,
                CooldownDuration1 = 60.0
            };

            var eternalClickyEnt = new MockItemEntity
            {
                ItemIid = eternalClickyIid,
                WeenieId = 0x70093000u,
                WeenieName = "Eternal Cloak of Displacement",
                Name = "Eternal Cloak of Displacement",
                WeenieProps = new MockWeenieProps { Name = "Eternal Cloak of Displacement", UsageActionDid = clickyUsageDid },
                Int32Props = { [0x100018ECu] = 3 } // MaxCharges=3, Charges=null, Inventory_Quantity=null!
            };
            mock.ItemEntities[eternalClickyIid] = eternalClickyEnt;

            // Stackable potion with Charges=0, MaxCharges=0, Inventory_Quantity=5
            potionEntity.Int32Props[0x100018E4u] = 0;
            potionEntity.Int32Props[0x100018ECu] = 0;
            potionEntity.Int32Props[0x10000026u] = 5;

            // Replace Bar 5 Slot 4 (bar=4, slot=3) with eternalClickyIid, and add Bar 5 Slot 6 (bar=4, slot=5) with transientClickyIid (NOT in ItemEntities on tick 1!)
            mock.HotbarSlots[0] = new MockHotbarSlot { Bar = 4, Slot = 3, ShortcutType = 2, ReferenceDid = 0u, ItemIid = eternalClickyIid };
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 4, Slot = 5, ShortcutType = 2, ReferenceDid = 0u, ItemIid = transientClickyIid });

            object sClicky = readSettings.Invoke(engine, null)!;
            Array clickyBuffArr = Array.CreateInstance(buffDefType, 3);
            clickyBuffArr.SetValue(MakeBuff("scroll-hf", "Cloak of Displacement", 0, 5, 4, 0u, null), 0);
            clickyBuffArr.SetValue(MakeBuff("goldskin-pot", "Goldskin Potion", 0, 5, 5, 0u, null), 1);
            clickyBuffArr.SetValue(MakeBuff("transient-clicky", "Boots of Speed", 0, 5, 6, 0u, null), 2);
            settingsType.GetProperty("Buffs")!.SetValue(sClicky, clickyBuffArr);
            saveSettings.Invoke(engine, [sClicky]);

            await mock.RaiseHotbarChangeAsync(4, 3);
            clockOffsetProp.SetValue(engine, 522.0);
            mock.ServerTimestamp = 50022.0;
            await (Task)tickOnce.Invoke(engine, null)!;

            object snapClicky1 = getHud.Invoke(engine, null)!;
            object eternalQueueItem = GetQueueItemById(snapClicky1, "scroll-hf");
            object eternalStatus = eternalQueueItem.GetType().GetProperty("Status")!.GetValue(eternalQueueItem)!;
            Assert(GetQueueItemReadinessName(eternalQueueItem) == "Ready",
                $"Equippable clicky with Charges=null, Qty=null, MaxCharges=3 must be Ready (never NoCharges!), got {GetQueueItemReadinessName(eternalQueueItem)}");
            Assert(eternalStatus.GetType().GetProperty("ChargesRemaining")!.GetValue(eternalStatus) is null,
                "Equippable clicky without 0x100018E4/0x10000026 must report ChargesRemaining == null");
            Assert(GetQueueItemReadinessName(GetQueueItemById(snapClicky1, "goldskin-pot")) == "Ready",
                "Stackable potion with Charges=0, MaxCharges=0, Qty=5 must be Ready");

            // Now populate transientClickyIid (Charges=3) on tick 2 -> must NOT have been negative-cached on tick 1!
            mock.ItemEntities[transientClickyIid] = new MockItemEntity
            {
                ItemIid = transientClickyIid,
                WeenieId = 0x70093010u,
                WeenieName = "Boots of Speed",
                Name = "Boots of Speed",
                WeenieProps = new MockWeenieProps { Name = "Boots of Speed", UsageActionDid = clickyUsageDid },
                Int32Props = { [0x100018E4u] = 3, [0x100018ECu] = 3, [0x10000026u] = 1 }
            };
            clockOffsetProp.SetValue(engine, 523.0);
            mock.ServerTimestamp = 50023.0;
            await (Task)tickOnce.Invoke(engine, null)!;

            object snapClicky2 = getHud.Invoke(engine, null)!;
            object bootsQueueItem = GetQueueItemById(snapClicky2, "transient-clicky");
            object bootsStatus = bootsQueueItem.GetType().GetProperty("Status")!.GetValue(bootsQueueItem)!;
            Assert(GetQueueItemReadinessName(bootsQueueItem) == "Ready",
                $"Transient null item entity on tick 1 must recover to Ready on tick 2 (zero negative-cache poisoning), got {GetQueueItemReadinessName(bootsQueueItem)}");
            Assert((int?)bootsStatus.GetType().GetProperty("ChargesRemaining")!.GetValue(bootsStatus) == 3,
                "Equippable clicky with Charges=3 must report ChargesRemaining == 3");

            Pass("v1.3.0 Bug #2: Hotbar items/scrolls/potions/clickies resolve 0x10001AE9 timers, eternal/charged clickies, slot replacement & zero negative-cache poisoning");
        }

        // --- M5. v1.3.0 Bug #3: Multi-Selector Spells (0x10002CB1 Spell_Selector & 0x10002CB2 Spell_Choice_Array) + Live .dat ---
        {
            const uint resistEnergyDid = 0x70005E2Bu;
            const uint resistSelectorDid = 0x70005E2Cu;
            const uint resistAcidChoiceDid = 0x70005E2Du;
            const uint resistMasterDid = 0x70005E2Eu;
            const uint resistTimer1 = 0x100030D5u;

            mock.WeenieProps[resistMasterDid] = new MockWeenieProps
            {
                Name = "Resist Energy",
                IsActive = true,
                CooldownTimer1 = resistTimer1,
                CooldownTimer2 = SpellGlobalCooldownTimerPropId,
                CooldownTimer3 = ActionGlobalCooldownTimerPropId,
                CooldownDuration1 = 3.0,
                GrantedEffectDids = [0x68000001]
            };
            mock.WeenieProps[resistAcidChoiceDid] = new MockWeenieProps
            {
                Name = "Resist Energy (Acid)",
                IsActive = true,
                SpellMasterDid = resistMasterDid
            };
            mock.WeenieProps[resistSelectorDid] = new MockWeenieProps
            {
                Name = "Resist Energy Selector",
                SpellChoiceArrayDids = [resistAcidChoiceDid]
            };
            mock.WeenieProps[resistEnergyDid] = new MockWeenieProps
            {
                Name = "Resist Energy",
                IsActive = true,
                SpellSelectorDid = resistSelectorDid
            };

            MethodInfo resolveMetaMethod = engineType.GetMethod("ResolveActionMetadata", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object resistMeta = resolveMetaMethod.Invoke(engine, [resistEnergyDid])!;
            uint[] resistTimers = (uint[])resistMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(resistMeta)!;
            double resistBaseCd = (double)resistMeta.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(resistMeta)!;
            Assert(resistTimers.SequenceEqual([resistTimer1, SpellGlobalCooldownTimerPropId, ActionGlobalCooldownTimerPropId]),
                $"Mock multi-selector 0x70005E2B must resolve [0x100030D5, 0x10001DCE, 0x10001DCF], got [{string.Join(", ", resistTimers.Select(t => $"0x{t:X8}"))}]");
            Assert(Math.Abs(resistBaseCd - 3.0) < 0.01, $"Mock multi-selector 0x70005E2B BaseCooldownSeconds must be 3.0, got {resistBaseCd}");

            // Live .dat verification against Steam DDO install when available on this machine (never C:\Games\StandingStoneGames)
            const string steamDdoDir = @"C:\Steam\steamapps\common\Dungeons and Dragons Online";
            string dh5RuntimeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DungeonHelper", "current");
            bool liveDatVerified = false;
            if (OperatingSystem.IsWindows()
                && File.Exists(Path.Combine(steamDdoDir, "client_gamelogic.dat"))
                && File.Exists(Path.Combine(dh5RuntimeDir, "log4net.dll")))
            {
                Type pmFactoryType = mock.Sdk.GetType("VoK.Sdk.Properties.PropertyMasterFactory")!;
                MethodInfo getPmMethod = pmFactoryType.GetMethod("GetPropertyMaster", [typeof(string)])!;
                object realPm = getPmMethod.Invoke(null, [steamDdoDir])!;
                MethodInfo getPropColl = realPm.GetType().GetMethod("GetPropertyCollection", [typeof(uint)])
                    ?? realPm.GetType().GetInterfaces().Select(i => i.GetMethod("GetPropertyCollection", [typeof(uint)])).First(m => m is not null)!;

                object liveDataProxy = MockDh5Host.CreateProxyPublic(mock.Sdk.GetType("VoK.Sdk.Ddo.IDdoGameDataProvider")!, (m, args) => m.Name switch
                {
                    "get_PropertyMaster" => realPm,
                    "GetWeenieProperties" => getPropColl.Invoke(realPm, [(uint)args[0]!]),
                    _ => m.ReturnType.IsValueType && m.ReturnType != typeof(void) ? Activator.CreateInstance(m.ReturnType) : null
                });
                object liveEventProxy = MockDh5Host.CreateProxyPublic(mock.Sdk.GetType("VoK.Sdk.Ddo.IDdoEventProvider")!, (_, _) => null);
                string liveTempDir = Path.Combine(tempWork, "live-dat-engine");
                Directory.CreateDirectory(liveTempDir);
                object liveEngine = Activator.CreateInstance(engineType, [liveDataProxy, liveEventProxy, liveTempDir])!;
                try
                {
                    object liveResistMeta = resolveMetaMethod.Invoke(liveEngine, [resistEnergyDid])!;
                    uint[] liveTimers = (uint[])liveResistMeta.GetType().GetProperty("CooldownTimerPropIds")!.GetValue(liveResistMeta)!;
                    double liveCd = (double)liveResistMeta.GetType().GetProperty("BaseCooldownSeconds")!.GetValue(liveResistMeta)!;
                    Assert(liveTimers.SequenceEqual([0x100030D5u, 0x10001DCEu, 0x10001DCFu]),
                        $"LIVE .dat 0x70005E2B (Resist Energy) must resolve [0x100030D5, 0x10001DCE, 0x10001DCF], got [{string.Join(", ", liveTimers.Select(t => $"0x{t:X8}"))}]");
                    Assert(Math.Abs(liveCd - 3.0) < 0.01,
                        $"LIVE .dat 0x70005E2B (Resist Energy) BaseCooldownSeconds must be 3.0, got {liveCd}");
                    liveDatVerified = true;
                }
                finally
                {
                    ((IDisposable)liveEngine).Dispose();
                }
            }

            Pass(liveDatVerified
                ? "v1.3.0 Bug #3: Multi-selector 0x70005E2B (Resist Energy) resolves [0x100030D5, 0x10001DCE, 0x10001DCF] & 3.0s against BOTH mocks & live Steam .dat"
                : "v1.3.0 Bug #3: Multi-selector 0x70005E2B (Resist Energy) resolves [0x100030D5, 0x10001DCE, 0x10001DCF] & 3.0s (mock; Steam .dat absent)");
        }

        // --- M6. v1.3.0 Hybrid Cast-Learning (Passive me.UpdateAsync Timer Diff) & Active "Record My Buffs" Mode ---
        {
            mock.EntityDoubleProps.Clear();
            mock.EntityInt32Props.Clear();
            mock.HotbarSlots.Clear();
            mock.ItemEntities.Clear();
            mock.ActiveEffects.Clear();
            mock.HotbarInvokes.Clear();

            // Set fast probe delays on engine for deterministic zero-flakiness testing
            engineType.GetProperty("PostCastProbeDelay1Ms", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, 10);
            engineType.GetProperty("PostCastProbeDelay2Ms", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, 25);
            MethodInfo waitProbeMethod = engineType.GetMethod("WaitForWatchedCastProbeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

            const uint mysteryBuffDid = 0x70095001u;
            const uint discoveredTimerId = 0x1000BEB8u;
            const uint preExistingTimerId = 0x1000AAAAu;
            mock.WeenieProps[mysteryBuffDid] = new MockWeenieProps { Name = "Mystery Elixir", IsActive = true }; // No static timers in .dat!
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 0, ShortcutType = 1, ReferenceDid = mysteryBuffDid }); // Bar 2 Slot 1

            object sLearn = readSettings.Invoke(engine, null)!;
            Array learnBuffArr = Array.CreateInstance(buffDefType, 1);
            learnBuffArr.SetValue(MakeBuff("mystery-elixir", "Mystery Elixir", 0, 2, 1, 0u, null), 0);
            settingsType.GetProperty("Buffs")!.SetValue(sLearn, learnBuffArr);
            settingsType.GetProperty("AutoLearnEffectDids")!.SetValue(sLearn, true);
            saveSettings.Invoke(engine, [sLearn]);

            clockOffsetProp.SetValue(engine, 550.0);
            mock.ServerTimestamp = 50050.0;
            await mock.RaiseHotbarChangeAsync(1, 0);
            await (Task)tickOnce.Invoke(engine, null)!;

            // Pre-existing unrelated cooldown timer on character before cast (should NOT be mis-learned if already known via tick/baseline)
            mock.EntityDoubleProps[preExistingTimerId] = 50090.0;

            // Cast Mystery Elixir -> then unknown server timer 0x1000BEB8 jumps on me.UpdateAsync(),
            // PLUS a non-timer 0x1000xxxx IDoubleProperty ("Timestamp_LastMove") AND out-of-range >3600s timer (0x1000FFFE) jump at the same time!
            mock.EntityDoubleProps[discoveredTimerId] = 50062.0; // 12s CD
            mock.EntityDoubleProps[0x1000FFFFu] = 50062.0; // Non-timer IDoubleProperty in (serverTs+0.05, serverTs+3600]!
            mock.EntityDoublePropNames[0x1000FFFFu] = "Timestamp_LastMove";
            mock.EntityDoubleProps[0x1000FFFEu] = 54000.0; // > serverTs + 3600.0 upper bound!
            object castMystery = castNext.Invoke(engine, [null, false])!;
            Assert((bool)castMystery.GetType().GetField("Item1")!.GetValue(castMystery)!, "Cast Mystery Elixir succeeds");

            await ((Task)waitProbeMethod.Invoke(engine, null)!).ConfigureAwait(false);

            object settingsAfterProbe = readSettings.Invoke(engine, null)!;
            Array buffsAfterProbe = (Array)settingsType.GetProperty("Buffs")!.GetValue(settingsAfterProbe)!;
            object mysteryDefAfter = buffsAfterProbe.GetValue(0)!;
            uint[] learnedTimers = (uint[]?)mysteryDefAfter.GetType().GetProperty("LearnedTimerPropIds")!.GetValue(mysteryDefAfter) ?? Array.Empty<uint>();
            Assert(learnedTimers.Contains(discoveredTimerId),
                $"Passive cast-watcher must discover & persist unknown CooldownTimer 0x{discoveredTimerId:X8}, got [{string.Join(", ", learnedTimers.Select(t => $"0x{t:X8}"))}]");
            Assert(!learnedTimers.Contains(0x1000FFFFu) && !learnedTimers.Contains(0x1000FFFEu),
                "Passive cast-watcher must NEVER learn non-timer 0x1000xxxx IDoubleProperty stats or >3600s timestamps when PropertyMaster is null");

            // Next Wave 2 tick MUST hydrate the newly learned timer 0x1000BEB8 via me.UpdateProperties!
            mock.HydrationHistory.Clear();
            clockOffsetProp.SetValue(engine, 553.0);
            mock.ServerTimestamp = 50053.0;
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(mock.HydrationHistory[^1].Contains(discoveredTimerId),
                "Subsequent me.UpdateProperties ticks must hydrate LearnedTimerPropIds (0x1000BEB8)");
            Assert(GetQueueItemReadinessName(GetQueueItemById(getHud.Invoke(engine, null)!, "mystery-elixir")) == "OnCooldown",
                "Learned timer 0x1000BEB8 must enforce OnCooldown readiness");

            // Active "Record My Buffs" mode (/bb record on -> manual casts -> /bb learn off)
            mock.EntityDoubleProps.Clear();
            mock.ActiveEffects.Clear();
            mock.ChatMessages.Clear();

            const uint recCoreDid = 0x70096001u;
            const uint recPrepDid = 0x70096002u;
            const uint recCoreTimer = 0x1000D001u;
            const uint recPrepTimer = 0x1000D002u;
            mock.WeenieProps[recCoreDid] = new MockWeenieProps { Name = "Stoneskin", IsActive = true };
            mock.WeenieProps[recPrepDid] = new MockWeenieProps { Name = "Action Boost: Haste", IsActive = true };
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 1, ShortcutType = 1, ReferenceDid = recCoreDid }); // Bar 2 Slot 2
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 2, ShortcutType = 1, ReferenceDid = recPrepDid }); // Bar 2 Slot 3
            await mock.RaiseHotbarChangeAsync(1, 1);
            await (Task)tickOnce.Invoke(engine, null)!;

            // Start CastAll first to verify turning Record ON cancels active CastSequence!
            await mock.InvokeChatCommandAsync("bb", "castall");
            await mock.InvokeChatCommandAsync("bb", "record on");
            Assert((bool)engineType.GetProperty("IsRecordingBuffRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(engine)!,
                "/bb record on must enable IsRecordingBuffRoutine");
            Assert(getHud.Invoke(engine, null)!.GetType().GetProperty("CastSequence")!.GetValue(getHud.Invoke(engine, null)!) is null,
                "Enabling Record My Buffs must stop any active CastSequence");

            // User manually casts Stoneskin (Bar 2 Slot 2, 300s duration -> Core) -> server timer 0x1000D001 jumps after cast!
            clockOffsetProp.SetValue(engine, 560.0);
            mock.ServerTimestamp = 50060.0;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 1u, refDid: recCoreDid);
            mock.EntityDoubleProps[recCoreTimer] = 50066.0;
            // Fire harmful, instantaneous, and guild effects -> ALL MUST BE IGNORED!
            await mock.RaiseEffectExpressAsync(7001, 0x69000091, duration: 30f, name: "Curse", isHarmful: true);
            await mock.RaiseEffectExpressAsync(7002, 0x69000092, duration: 0f, name: "Heal Pulse", isInstantaneous: true);
            await mock.RaiseEffectExpressAsync(7003, 0x69000093, duration: 3600f, name: "Guild Buff", isGuildBuff: true);
            // Now real Stoneskin buff lands at +0.85s (learns windup ~0.85s!)
            clockOffsetProp.SetValue(engine, 560.85);
            mock.ServerTimestamp = 50060.85;
            await mock.RaiseEffectExpressAsync(7010, 0x69000001, duration: 300f, name: "Stoneskin");
            await ((Task)waitProbeMethod.Invoke(engine, null)!).ConfigureAwait(false);

            // User manually casts Action Boost: Haste (Bar 2 Slot 3, 20s <= 60s -> PreFight) -> server timer 0x1000D002 jumps after cast!
            clockOffsetProp.SetValue(engine, 565.0);
            mock.ServerTimestamp = 50065.0;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 2u, refDid: recPrepDid);
            mock.EntityDoubleProps[recPrepTimer] = 50095.0;
            clockOffsetProp.SetValue(engine, 565.10);
            mock.ServerTimestamp = 50065.10;
            await mock.RaiseEffectExpressAsync(7011, 0x69000002, duration: 20f, name: "Action Boost: Haste");
            await ((Task)waitProbeMethod.Invoke(engine, null)!).ConfigureAwait(false);

            // Cast Stoneskin a SECOND time -> must enrich without creating a duplicate BuffDefinition!
            clockOffsetProp.SetValue(engine, 570.0);
            mock.ServerTimestamp = 50070.0;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 1u, refDid: recCoreDid);
            await mock.RaiseEffectExpressAsync(7010, 0x69000001, duration: 300f, name: "Stoneskin");
            await ((Task)waitProbeMethod.Invoke(engine, null)!).ConfigureAwait(false);

            object settingsAfterRec = readSettings.Invoke(engine, null)!;
            Array recordedBuffs = (Array)settingsType.GetProperty("Buffs")!.GetValue(settingsAfterRec)!;
            Assert(recordedBuffs.Length == 3,
                $"Expected 3 total buffs (1 existing + 2 recorded, 0 duplicates, 0 harmful/instant/guild), got {recordedBuffs.Length}");

            object? stoneskinDef = null;
            object? boostDef = null;
            foreach (object b in recordedBuffs)
            {
                string dn = (string)b.GetType().GetProperty("DisplayName")!.GetValue(b)!;
                if (dn == "Stoneskin") stoneskinDef = b;
                if (dn == "Action Boost: Haste") boostDef = b;
            }
            Assert(stoneskinDef is not null && boostDef is not null, "Both Stoneskin and Action Boost: Haste must be recorded");
            Assert(stoneskinDef!.GetType().GetProperty("Category")!.GetValue(stoneskinDef)!.ToString() == "Essential",
                "Stoneskin (300s > 60s) must be classified as Essential (Core)");
            Assert(boostDef!.GetType().GetProperty("Category")!.GetValue(boostDef)!.ToString() == "PreFight",
                "Action Boost: Haste (20s <= 60s) must be classified as PreFight");
            Assert(((int[])stoneskinDef.GetType().GetProperty("EffectDids")!.GetValue(stoneskinDef)!).Contains(0x69000001),
                "Recorded Stoneskin must capture EffectDid 0x69000001");
            Assert(((uint[])stoneskinDef.GetType().GetProperty("LearnedTimerPropIds")!.GetValue(stoneskinDef)!).Contains(recCoreTimer),
                "Recorded Stoneskin must capture learned cooldown timer 0x1000D001");
            Assert((double)stoneskinDef.GetType().GetProperty("LearnedCastWindupSeconds")!.GetValue(stoneskinDef)! >= 0.80,
                "Recorded Stoneskin must learn cast windup (~0.85s)");
            Assert(((uint[])boostDef.GetType().GetProperty("LearnedTimerPropIds")!.GetValue(boostDef)!).Contains(recPrepTimer),
                "Recorded Action Boost: Haste must capture learned cooldown timer 0x1000D002");
            Assert((int)engineType.GetProperty("RecordedBuffCountThisSession", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(engine)! == 2,
                "RecordedBuffCountThisSession must count 2 unique recorded buffs (not double-counting duplicate cast)");

            // Non-interference during Record My Buffs: moving (OnUserInputState/OnUserInput), pressing hotkeys, and dead-character guard!
            await mock.RaiseUserInputStateAsync(1u, pressed: true, timestamp: 100ul);
            await mock.RaiseUserInputAsync(2u, timestamp: 101ul);
            await mock.RaiseSdkKeyAsync(0x31, ctrl: false, shift: false, alt: false, win: false, isDown: true);
            await mock.RaiseSdkKeyAsync(0x31, ctrl: false, shift: false, alt: false, win: false, isDown: false);
            Assert((bool)engineType.GetProperty("IsRecordingBuffRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(engine)!,
                "Moving or pressing hotkeys during Record My Buffs must NEVER stop or interfere with recording");

            // Dead character guard: while dead (LifeState == 2), manual hotbar clicks + effects MUST NOT be recorded!
            mock.LifeState = 2; // LifeStateDead -> IsDead = true
            clockOffsetProp.SetValue(engine, 572.0);
            mock.ServerTimestamp = 50072.0;
            await (Task)tickOnce.Invoke(engine, null)!;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 8u, refDid: 0x70096099u);
            await mock.RaiseEffectExpressAsync(7099, 0x69000099, duration: 300f, name: "Soulstone Lingering Aura");
            mock.LifeState = 4; // LifeStateAlive -> IsDead = false
            clockOffsetProp.SetValue(engine, 573.0);
            mock.ServerTimestamp = 50073.0;
            await (Task)tickOnce.Invoke(engine, null)!;
            Assert(((Array)settingsType.GetProperty("Buffs")!.GetValue(readSettings.Invoke(engine, null)!)!).Length == 3,
                "Record My Buffs must NOT learn buffs cast while character is dead");

            // CRITICAL MULTI-BUFF SEQUENTIAL MANUAL CAST ISOLATION (Buff A at t=0, Buff B at t=1.2s while Buff A's 5s timer is still running
            // AND before Buff A's delayed bottle effect lands at t=1.35s!):
            // Buff A and Buff B MUST NOT steal each other's LearnedTimerPropIds or swap EffectDids!
            const uint seqBottleADid = 0x70097001u;
            const uint seqBottleBDid = 0x70097002u;
            const uint seqTimerA = 0x1000BEB8u;
            const uint seqTimerB = 0x1000BEB9u;
            mock.WeenieProps[seqBottleADid] = new MockWeenieProps { Name = "Vial of Ward", IsActive = true }; // Grants differently-named effect 0x69000011!
            mock.WeenieProps[seqBottleBDid] = new MockWeenieProps { Name = "Vial of Fleetness", IsActive = true }; // Grants differently-named effect 0x69000012!
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 3, ShortcutType = 1, ReferenceDid = seqBottleADid }); // Bar 2 Slot 4
            mock.HotbarSlots.Add(new MockHotbarSlot { Bar = 1, Slot = 4, ShortcutType = 1, ReferenceDid = seqBottleBDid }); // Bar 2 Slot 5
            await mock.RaiseHotbarChangeAsync(1, 3);
            await (Task)tickOnce.Invoke(engine, null)!;

            // Slow PostCastProbeDelay2Ms to 1350ms to mirror production while Buff B is clicked at +1.20s (< 1.35s)!
            engineType.GetProperty("PostCastProbeDelay1Ms", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, 15);
            engineType.GetProperty("PostCastProbeDelay2Ms", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, 400);

            mock.EntityDoubleProps.Clear();
            // Cast Buff A at t=580.0; its 5.0s timer (seqTimerA = 50085.0) activates on bottle throw/impact before t=581.2
            clockOffsetProp.SetValue(engine, 580.0);
            mock.ServerTimestamp = 50080.0;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 3u, refDid: seqBottleADid);
            mock.EntityDoubleProps[seqTimerA] = 50085.0; // 5.0s timer still > serverTs + 0.05 when Buff B is cast at 50081.2!

            // At t=581.20 (+1.20s, BEFORE Buff A's effect lands and while seqTimerA=50085.0 is still active!): user casts Buff B!
            clockOffsetProp.SetValue(engine, 581.20);
            mock.ServerTimestamp = 50081.20;
            await mock.RaiseHotbarUsageAsync(bar: 1u, slot: 4u, refDid: seqBottleBDid);
            mock.EntityDoubleProps[seqTimerB] = 50087.20; // Buff B's own 6.0s timer jumps AFTER Buff B's cast!

            // At t=581.35 (+1.35s after Buff A, +0.15s after Buff B): Buff A's effect ("Aegis Barrier" 0x69000011) lands FIRST!
            clockOffsetProp.SetValue(engine, 581.35);
            mock.ServerTimestamp = 50081.35;
            await mock.RaiseEffectExpressAsync(7021, 0x69000011, duration: 300f, name: "Aegis Barrier");

            // At t=582.10 (+0.90s after Buff B): Buff B's effect (" Zephyr Stride" 0x69000012) lands SECOND!
            clockOffsetProp.SetValue(engine, 582.10);
            mock.ServerTimestamp = 50082.10;
            await mock.RaiseEffectExpressAsync(7022, 0x69000012, duration: 300f, name: "Zephyr Stride");

            await ((Task)waitProbeMethod.Invoke(engine, null)!).ConfigureAwait(false);

            Array seqBuffsAfter = (Array)settingsType.GetProperty("Buffs")!.GetValue(readSettings.Invoke(engine, null)!)!;
            object? vialADef = null;
            object? vialBDef = null;
            foreach (object b in seqBuffsAfter)
            {
                string dn = (string)b.GetType().GetProperty("DisplayName")!.GetValue(b)!;
                if (dn == "Vial of Ward") vialADef = b;
                if (dn == "Vial of Fleetness") vialBDef = b;
            }
            Assert(vialADef is not null && vialBDef is not null, "Both sequential manual buffs (Vial of Ward & Vial of Fleetness) must be recorded");
            int[] vialAEffs = (int[])vialADef!.GetType().GetProperty("EffectDids")!.GetValue(vialADef)!;
            int[] vialBEffs = (int[])vialBDef!.GetType().GetProperty("EffectDids")!.GetValue(vialBDef)!;
            uint[] vialATimers = (uint[])vialADef.GetType().GetProperty("LearnedTimerPropIds")!.GetValue(vialADef)!;
            uint[] vialBTimers = (uint[])vialBDef.GetType().GetProperty("LearnedTimerPropIds")!.GetValue(vialBDef)!;
            double vialAWindup = (double)vialADef.GetType().GetProperty("LearnedCastWindupSeconds")!.GetValue(vialADef)!;

            Assert(vialAEffs.SequenceEqual([0x69000011]),
                $"Sequential Buff A must capture ONLY its own EffectDid 0x69000011 (no swap!), got [{string.Join(", ", vialAEffs.Select(e => $"0x{e:X8}"))}]");
            Assert(vialBEffs.SequenceEqual([0x69000012]),
                $"Sequential Buff B must capture ONLY its own EffectDid 0x69000012 (no swap!), got [{string.Join(", ", vialBEffs.Select(e => $"0x{e:X8}"))}]");
            Assert(vialATimers.SequenceEqual([seqTimerA]),
                $"Sequential Buff A must learn ONLY 0x{seqTimerA:X8}, got [{string.Join(", ", vialATimers.Select(t => $"0x{t:X8}"))}]");
            Assert(vialBTimers.SequenceEqual([seqTimerB]),
                $"Sequential Buff B must learn ONLY 0x{seqTimerB:X8} (NEVER stealing Buff A's running 0x{seqTimerA:X8}!), got [{string.Join(", ", vialBTimers.Select(t => $"0x{t:X8}"))}]");
            Assert(Math.Abs(vialAWindup - 1.35) < 0.02,
                $"Sequential Buff A LearnedCastWindupSeconds must reflect real 1.35s effect arrival (not probe timer wakeup), got {vialAWindup:0.00}");

            // Toggle OFF via /bb learn off alias
            await mock.InvokeChatCommandAsync("bb", "learn off");
            Assert(!(bool)engineType.GetProperty("IsRecordingBuffRoutine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(engine)!,
                "/bb learn off must disable IsRecordingBuffRoutine");

            mock.CharacterId = 0UL;
            mock.EntityName = "";
            mock.FallbackCharacterName = "";
            await mock.RaiseLogoutAsync();
            Pass("v1.3.0 Hybrid Cast-Learning (me.UpdateAsync timer diff + LearnedTimerPropIds hydration) & Record My Buffs (/bb record & /bb learn)");
        }

        // --- N. ResetUi() & Clean Dispose() ---
        object sBeforeReset = readSettings.Invoke(engine, null)!;
        settingsType.GetProperty("HudX")!.SetValue(sBeforeReset, 0.25);
        settingsType.GetProperty("HudY")!.SetValue(sBeforeReset, 0.75);
        saveSettings.Invoke(engine, [sBeforeReset]);

        bool resetOk = (bool)iPluginType.GetMethod("ResetUi")!.Invoke(plugin, null)!;
        Assert(resetOk, "ResetUi() must return true");
        object sAfterReset = readSettings.Invoke(engine, null)!;
        Assert(Math.Abs((double)settingsType.GetProperty("HudX")!.GetValue(sAfterReset)! - 0.82) < 1e-6, "ResetUi must restore DefaultHudX (0.82)");
        Assert(Math.Abs((double)settingsType.GetProperty("HudY")!.GetValue(sAfterReset)! - 0.16) < 1e-6, "ResetUi must restore DefaultHudY (0.16)");

        iPluginType.GetMethod("Dispose")!.Invoke(plugin, null);
        Assert(File.Exists(Path.Combine(settingsFolder, "buff-bot.json")), "Dispose() must flush pending settings save to disk");
        Pass("ResetUi() coordinate restoration & clean Dispose() save flush");
    }

    private static string GetQueueItemBuffId(object queueItem)
    {
        object status = queueItem.GetType().GetProperty("Status")!.GetValue(queueItem)!;
        object def = status.GetType().GetProperty("Definition")!.GetValue(status)!;
        return (string)def.GetType().GetProperty("Id")!.GetValue(def)!;
    }

    private static string GetQueueItemReadinessName(object queueItem)
    {
        object status = queueItem.GetType().GetProperty("Status")!.GetValue(queueItem)!;
        return status.GetType().GetProperty("Readiness")!.GetValue(status)!.ToString()!;
    }

    private static object GetQueueItemById(object snapshot, string buffId)
    {
        Array q = (Array)snapshot.GetType().GetProperty("Queue")!.GetValue(snapshot)!;
        foreach (object item in q)
        {
            if (GetQueueItemBuffId(item) == buffId)
                return item;
        }
        throw new Exception($"Buff '{buffId}' not found in queue");
    }

    private static object GetStatusById(object snapshot, string buffId)
    {
        Array statuses = (Array)snapshot.GetType().GetProperty("AllStatuses")!.GetValue(snapshot)!;
        foreach (object st in statuses)
        {
            object def = st.GetType().GetProperty("Definition")!.GetValue(st)!;
            if ((string)def.GetType().GetProperty("Id")!.GetValue(def)! == buffId)
                return st;
        }
        throw new Exception($"Status '{buffId}' not found in AllStatuses");
    }

    private static int[] GetBuffEffectDids(object settings, string buffId)
    {
        Array buffs = (Array)settings.GetType().GetProperty("Buffs")!.GetValue(settings)!;
        foreach (object b in buffs)
        {
            if ((string)b.GetType().GetProperty("Id")!.GetValue(b)! == buffId)
                return (int[]?)b.GetType().GetProperty("EffectDids")!.GetValue(b) ?? Array.Empty<int>();
        }
        throw new Exception($"Buff '{buffId}' not found in settings");
    }

    // =========================================================================
    // Mock VoK.Sdk 5.3.0.0 Host (DispatchProxy + Pure-Managed HotKeyEventArgs)
    // =========================================================================

    private sealed class MockWeenieProps
    {
        public string? Name { get; set; }
        public string? QualifiedName { get; set; }
        public string? EffectName { get; set; }
        public uint SpellDid { get; set; }
        public uint SpellMasterDid { get; set; }
        public uint SpellSelectorDid { get; set; }
        public uint UsageActionDid { get; set; }
        public uint EnhancementCellFeatDid { get; set; }
        public uint FeatBaseFeatDid { get; set; }
        public uint GrantedSpellDid { get; set; }
        public uint[]? GrantedSpellsArrayDids { get; set; }
        public int[]? GrantedEffectDids { get; set; }
        public int[]? ExecutionEffectDids { get; set; }
        public int[]? UseEffectDids { get; set; }
        public uint[]? SpellArrayDids { get; set; }
        public uint TogglePropertyName { get; set; }
        public uint CooldownTimer1 { get; set; }
        public uint CooldownTimer2 { get; set; }
        public uint CooldownTimer3 { get; set; }
        public double CooldownDuration1 { get; set; }
        public bool ExposeTimersOnlyViaGenericGetProperty { get; set; }
        public bool ThrowInvalidCastOnGenericGetProperty { get; set; }
        public uint ChargePropId { get; set; }
        public int SpCost { get; set; }
        public bool IsActive { get; set; }
        public bool IsToggle { get; set; }
        public bool IsHarmful { get; set; }
        public bool EffectIsHarmful { get; set; }
        public bool EffectIsInstantaneous { get; set; }
        public bool IsGuildBuff { get; set; }
        public uint[]? SpellChoiceArrayDids { get; set; }
        public int TargetType { get; set; }
        public long? SpellMetamagicFlags { get; set; }
        public long? FeatMetamagicFlags { get; set; }
    }

    private sealed class MockHotbarSlot
    {
        public uint Bar { get; set; }
        public uint Slot { get; set; }
        public uint ShortcutType { get; set; }
        public uint ReferenceDid { get; set; }
        public ulong ItemIid { get; set; }
        public ushort MetamagicsOn { get; set; }
        public ushort MetamagicsOff { get; set; }
    }

    private sealed class MockActiveEffect
    {
        public int EffectId { get; set; }
        public int EffectDid { get; set; }
        public string Name { get; set; } = "";
        public float? Duration { get; set; }
        public DateTime? Expiration { get; set; }
        public bool IsPaused { get; set; }
        public bool IsGuildBuff { get; set; }
    }

    private sealed class MockItemEntity
    {
        public ulong ItemIid { get; set; }
        public uint? WeenieId { get; set; }
        public string WeenieName { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsDeleted { get; set; }
        public MockWeenieProps? WeenieProps { get; set; }
        public Dictionary<uint, int> Int32Props { get; } = new();
        public List<uint[]> HydrationHistory { get; } = new();
    }

    private sealed class MockDh5Host
    {
        public readonly Assembly Sdk;
        public readonly object DataProxy;
        public readonly object EventProxy;

        public string ServerName = "Khyber";
        public ulong CharacterId = 1;
        public string EntityName = "";
        public string FallbackCharacterName = "Ori";
        public bool InTown;
        public int LifeState = 4;
        public int SelfSpellPoints = 1000;
        public double ServerTimestamp = 1000.0;
        public bool FailTargetedHotbarForSlot0;
        public bool FailNextHydration;
        public int GetActiveEffectsCallCount;
        public int GetHotbarMapCallCount;
        public readonly Dictionary<uint, int> WeeniePropCallCounts = new();

        // Wave 1 concurrency barrier
        public bool EnableWave1Barrier;
        public bool Wave1BothStartedConcurrently;
        private int _wave1Entered;
        private TaskCompletionSource<bool>? _wave1Gate;

        public readonly List<uint[]> HydrationHistory = new();
        public int CharacterNameAsyncCalls;
        public readonly List<(uint Bar, uint Slot, ulong? Target)> HotbarInvokes = new();
        public readonly List<(uint Bar, uint Slot, uint ShortcutType, uint Did, ushort On, ushort Off)> SetHotbarShortcutCalls = new();
        public readonly List<(uint ActionDid, ulong Target)> ActionInvokes = new();
        public readonly List<string> ChatMessages = new();

        public readonly Dictionary<uint, double> EntityDoubleProps = new();
        public readonly Dictionary<uint, string> EntityDoublePropNames = new();
        public readonly Dictionary<uint, float> EntityFloatProps = new();
        public readonly Dictionary<uint, int> EntityInt32Props = new();
        public readonly HashSet<uint> EntityCorruptTimerProps = new();
        public readonly Dictionary<uint, MockWeenieProps> WeenieProps = new();
        public readonly Dictionary<ulong, MockItemEntity> ItemEntities = new();
        public readonly List<MockHotbarSlot> HotbarSlots = new();
        public readonly Dictionary<int, MockActiveEffect> ActiveEffects = new();
        public readonly List<uint> PreparedSpells = new();
        public readonly List<uint> KnownSpells = new();
        public readonly List<(string Name, List<uint> Dids)> Enhancements = new();
        public readonly List<(string Name, List<uint> Dids)> DestinyTrees = new();
        public readonly List<(string Name, List<uint> Dids)> ReaperTrees = new();
        public readonly List<uint> CharacterFeatDids = new();
        public readonly List<uint> CharacterBuildSpellDids = new();

        private readonly List<Delegate> _effectExpressHandlers = new();
        private readonly List<Delegate> _effectSuppressHandlers = new();
        private readonly List<Delegate> _effectDurationHandlers = new();
        private readonly List<Delegate> _effectAblativeHandlers = new();
        private readonly List<Delegate> _effectDialogHandlers = new();
        private readonly List<Delegate> _hotbarUsageHandlers = new();
        private readonly List<Delegate> _hotbarChangeHandlers = new();
        private readonly List<Delegate> _keyDownHandlers = new();
        private readonly List<Delegate> _keyUpHandlers = new();
        private readonly List<Delegate> _loginHandlers = new();
        private readonly List<Delegate> _logoutHandlers = new();
        private readonly List<Delegate> _progressStartHandlers = new();
        private readonly List<Delegate> _progressStopHandlers = new();
        private readonly List<Delegate> _runScriptHandlers = new();
        private readonly List<Delegate> _userInputStateHandlers = new();
        private readonly List<Delegate> _userInputHandlers = new();
        private readonly List<Delegate> _levelupHandlers = new();
        private readonly List<Delegate> _allEnhancementsHandlers = new();
        private readonly List<Delegate> _enhancementTreeHandlers = new();
        private readonly Dictionary<string, Delegate> _chatHandlers = new(StringComparer.OrdinalIgnoreCase);

        public MockDh5Host(Assembly sdk)
        {
            Sdk = sdk;
            DataProxy = CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IDdoGameDataProvider")!, HandleDataCall);
            EventProxy = CreateProxy(sdk.GetType("VoK.Sdk.Ddo.IDdoEventProvider")!, HandleEventCall);
        }

        private object? HandleDataCall(MethodInfo m, object?[] args)
        {
            switch (m.Name)
            {
                case "InTownAsync":
                    return RunWave1Async(() => (bool?)InTown);
                case "GetCurrentCharacterAsync":
                    return RunWave1TypedAsync(Sdk.GetType("VoK.Sdk.IEntity")!, () => CreateSelfEntityProxy());
                case "GetCurrentCharacterNameAsync":
                    CharacterNameAsyncCalls++;
                    return Task.FromResult(FallbackCharacterName);
                case "GetCurrentCharacterId":
                    return CharacterId > 0 ? (ulong?)CharacterId : null;
                case "GetServerName":
                    return ServerName;
                case "GetServerTimestamp":
                    return ServerTimestamp;
                case "get_PropertyMaster":
                    return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IPropertyMaster")!, (_, _) => null);
                case "GetWeenieProperties":
                {
                    uint did = (uint)args[0]!;
                    WeeniePropCallCounts[did] = WeeniePropCallCounts.GetValueOrDefault(did) + 1;
                    return WeenieProps.TryGetValue(did, out var wp) ? CreateWeeniePropsProxy(wp) : null;
                }
                case "GetHotbarMap":
                    GetHotbarMapCallCount++;
                    return CreateHotbarArray();
                case "GetActiveEffects":
                    GetActiveEffectsCallCount++;
                    return CreateActiveEffectsDict();
                case "GetSpellbooks":
                    return CreateSpellbooksList();
                case "get_Enhancements":
                    return CreateEnhancementTreesList(Enhancements);
                case "get_DestinyTrees":
                    return CreateEnhancementTreesList(DestinyTrees);
                case "get_ReaperTrees":
                    return CreateEnhancementTreesList(ReaperTrees);
                case "GetCharacterBuildDataAsync":
                    return CreateCharacterBuildTask();
                case "GetEntityAsync":
                {
                    ulong reqId = (ulong)args[0]!;
                    Type entityType = Sdk.GetType("VoK.Sdk.IEntity")!;
                    object? entObj = reqId == CharacterId
                        ? CreateSelfEntityProxy()
                        : (ItemEntities.TryGetValue(reqId, out var itemEnt) ? CreateItemEntityProxy(itemEnt) : null);
                    return typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(entityType).Invoke(null, [entObj])!;
                }
                case "InvokeHotbar":
                {
                    uint bar = (uint)args[0]!;
                    uint slot = (uint)args[1]!;
                    ulong? target = (ulong?)args[2];
                    HotbarInvokes.Add((bar, slot, target));
                    if (FailTargetedHotbarForSlot0 && bar == 0 && slot == 0 && target.HasValue)
                        return false;
                    return true;
                }
                case "SetHotbarShortcut":
                {
                    uint bar = (uint)args[0]!;
                    uint slot = (uint)args[1]!;
                    uint st = (uint)args[2]!;
                    uint did = (uint)args[3]!;
                    ushort on = (ushort)args[4]!;
                    ushort off = (ushort)args[5]!;
                    SetHotbarShortcutCalls.Add((bar, slot, st, did, on, off));
                    var existing = HotbarSlots.FirstOrDefault(s => s.Bar == bar && s.Slot == slot);
                    if (existing is not null)
                    {
                        existing.ShortcutType = st;
                        existing.ReferenceDid = did;
                        existing.MetamagicsOn = on;
                        existing.MetamagicsOff = off;
                    }
                    return true;
                }
                case "InvokeAction":
                {
                    uint did = (uint)args[0]!;
                    ulong target = (ulong)args[1]!;
                    ActionInvokes.Add((did, target));
                    return null;
                }
                case "Print":
                    ChatMessages.Add((string)args[0]!);
                    return true;
                case "get_RunningForward":
                case "get_WalkingForward":
                case "get_RunningBackward":
                case "get_WalkingBackward":
                case "get_TurnLeft":
                case "get_TurnRight":
                case "get_StrafeLeft":
                case "get_StrafeRight":
                case "IsHeldAttack":
                    throw new InvalidOperationException($"FORBIDDEN_NATIVE_MOVEMENT_CALL: {m.Name}");
                default:
                    return m.ReturnType.IsValueType && m.ReturnType != typeof(void)
                        ? Activator.CreateInstance(m.ReturnType)
                        : null;
            }
        }

        private object RunWave1TypedAsync(Type resultType, Func<object> factory)
        {
            Type tcsType = typeof(TaskCompletionSource<>).MakeGenericType(resultType);
            object tcs = Activator.CreateInstance(tcsType, TaskCreationOptions.RunContinuationsAsynchronously)!;
            MethodInfo setResult = tcsType.GetMethod("TrySetResult")!;
            _ = Task.Run(async () =>
            {
                object val = await RunWave1Async(factory).ConfigureAwait(false);
                setResult.Invoke(tcs, [val]);
            });
            return tcsType.GetProperty("Task")!.GetValue(tcs)!;
        }

        private async Task<T> RunWave1Async<T>(Func<T> factory)
        {
            if (EnableWave1Barrier)
            {
                _wave1Gate ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (Interlocked.Increment(ref _wave1Entered) >= 2)
                {
                    Wave1BothStartedConcurrently = true;
                    _wave1Gate.TrySetResult(true);
                }
                else
                {
                    await Task.WhenAny(_wave1Gate.Task, Task.Delay(500)).ConfigureAwait(false);
                }
            }
            return factory();
        }

        private object? HandleEventCall(MethodInfo m, object?[] args) => m.Name switch
        {
            "get_OnEffectExpress" => CreateRegistrarProxy(m.ReturnType, _effectExpressHandlers),
            "get_OnEffectSuppress" => CreateRegistrarProxy(m.ReturnType, _effectSuppressHandlers),
            "get_OnEffectUpdateDuration" => CreateRegistrarProxy(m.ReturnType, _effectDurationHandlers),
            "get_OnEffectAblativeUse" => CreateRegistrarProxy(m.ReturnType, _effectAblativeHandlers),
            "get_OnEffectDialog" => CreateRegistrarProxy(m.ReturnType, _effectDialogHandlers),
            "get_OnHotbarUsage" => CreateRegistrarProxy(m.ReturnType, _hotbarUsageHandlers),
            "get_OnHotbarChange" => CreateRegistrarProxy(m.ReturnType, _hotbarChangeHandlers),
            "get_KeyDown" => CreateRegistrarProxy(m.ReturnType, _keyDownHandlers),
            "get_KeyUp" => CreateRegistrarProxy(m.ReturnType, _keyUpHandlers),
            "get_OnLogin" => CreateRegistrarProxy(m.ReturnType, _loginHandlers),
            "get_OnLogout" => CreateRegistrarProxy(m.ReturnType, _logoutHandlers),
            "get_OnProgressStart" => CreateRegistrarProxy(m.ReturnType, _progressStartHandlers),
            "get_OnProgressStop" => CreateRegistrarProxy(m.ReturnType, _progressStopHandlers),
            "get_OnRunScript" => CreateRegistrarProxy(m.ReturnType, _runScriptHandlers),
            "get_OnUserInputState" => CreateRegistrarProxy(m.ReturnType, _userInputStateHandlers),
            "get_OnUserInput" => CreateRegistrarProxy(m.ReturnType, _userInputHandlers),
            "get_OnLevelup" => CreateRegistrarProxy(m.ReturnType, _levelupHandlers),
            "get_OnAllEnhancementsUpdated" => CreateRegistrarProxy(m.ReturnType, _allEnhancementsHandlers),
            "get_OnEnhancementTreeUpdated" => CreateRegistrarProxy(m.ReturnType, _enhancementTreeHandlers),
            "get_OnChatCommand" => CreateKeyedRegistrarProxy(m.ReturnType, _chatHandlers),
            _ => null
        };

        public async Task RaiseLevelupAsync()
        {
            foreach (var h in _levelupHandlers)
                await (Task)h.DynamicInvoke(new object?[] { null })!;
        }

        public async Task RaiseProgressStartAsync(string text)
        {
            foreach (var h in _progressStartHandlers)
                await (Task)h.DynamicInvoke(text)!;
        }

        public async Task RaiseProgressStopAsync(string text)
        {
            foreach (var h in _progressStopHandlers)
                await (Task)h.DynamicInvoke(text)!;
        }

        public async Task RaiseRunScriptAsync(ulong scriptSourceIid, uint fxId = 1u)
        {
            Type scriptArgsType = Sdk.GetType("VoK.Sdk.Ddo.ScriptEventArgs")!;
            ConstructorInfo ctor = scriptArgsType
                .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(c => c.GetParameters().Length == 5);
            ParameterInfo[] parms = ctor.GetParameters();
            object? ConvertArg(object raw, Type targetType)
            {
                Type u = Nullable.GetUnderlyingType(targetType) ?? targetType;
                return Convert.ChangeType(raw, u, CultureInfo.InvariantCulture);
            }
            object args = ctor.Invoke([
                ConvertArg(fxId, parms[0].ParameterType),
                ConvertArg(0u, parms[1].ParameterType),
                ConvertArg(scriptSourceIid, parms[2].ParameterType),
                ConvertArg(scriptSourceIid, parms[3].ParameterType),
                null
            ]);
            foreach (var h in _runScriptHandlers)
                await (Task)h.DynamicInvoke(args)!;
        }

        public async Task RaiseHotbarUsageAsync(uint bar, uint slot, uint refDid, ulong itemIid = 0ul, uint shortcutType = 1u)
        {
            Type slotType = Sdk.GetType("VoK.Sdk.Ddo.IHotbarSlot")!;
            object proxy = CreateProxy(slotType, (m, _) => m.Name switch
            {
                "get_Bar" => bar,
                "get_Slot" => slot,
                "get_ReferenceDid" => refDid,
                "get_ItemIid" => itemIid,
                "get_ShortcutType" => shortcutType,
                _ => null
            });
            foreach (var h in _hotbarUsageHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
        }

        public async Task RaiseUserInputStateAsync(uint inputAction, bool pressed, ulong timestamp)
        {
            Type inputStateType = Sdk.GetType("VoK.Sdk.Ddo.InputState")!;
            object stateVal = Enum.Parse(inputStateType, pressed ? "Pressed" : "Released");
            foreach (var h in _userInputStateHandlers)
                await (Task)h.DynamicInvoke(inputAction, stateVal, timestamp)!;
        }

        public async Task RaiseUserInputAsync(uint inputAction, ulong timestamp)
        {
            foreach (var h in _userInputHandlers)
                await (Task)h.DynamicInvoke(inputAction, timestamp)!;
        }

        public async Task RaiseHotbarChangeAsync(uint bar, uint slot)
        {
            Type argsType = Sdk.GetType("VoK.Sdk.Ddo.HotbarChangeArgs")!;
            ConstructorInfo? ctor = argsType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(c => c.GetParameters().Length == 2);
            object args = ctor is not null
                ? ctor.Invoke([bar, slot])
                : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(argsType);
            foreach (var h in _hotbarChangeHandlers)
                await (Task)h.DynamicInvoke(args)!;
        }

        // CRITICAL LINUX CI RULE: pure-managed internal 8-arg HotKeyEventArgs ctor (ZERO FromKeys / user32 MapVirtualKey!)
        public async Task RaiseSdkKeyAsync(int vk, bool ctrl, bool shift, bool alt, bool win, bool isDown)
        {
            Type hkType = Sdk.GetType("VoK.Sdk.Events.HotKeyEventArgs")!;
            ConstructorInfo ctor = hkType
                .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(c => c.GetParameters().Length == 8);
            object args = ctor.Invoke([vk, 0u, ctrl, shift, alt, win, !isDown, isDown]);
            var handlers = isDown ? _keyDownHandlers : _keyUpHandlers;
            foreach (var h in handlers)
                await (Task)h.DynamicInvoke(args)!;
        }

        public async Task RaiseEffectExpressAsync(
            int effectId,
            int effectDid,
            float? duration,
            string? name = null,
            bool isGuildBuff = false,
            int? ablativeReduction = null,
            double? applicationTimestamp = null,
            DateTime? createdDateTime = null,
            bool isHarmful = false,
            bool isInstantaneous = false)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type propListType = typeof(List<>).MakeGenericType(propType);
            object? propsList = null;
            if (!string.IsNullOrEmpty(name) || isGuildBuff || isHarmful || isInstantaneous)
            {
                propsList = Activator.CreateInstance(propListType)!;
                MethodInfo addProp = propListType.GetMethod("Add")!;
                if (!string.IsNullOrEmpty(name))
                    addProp.Invoke(propsList, [CreateStringPropertyProxy(ActionNameStringInfoPropertyId, "Name", name)]);
                if (isGuildBuff)
                    addProp.Invoke(propsList, [CreateInt32PropertyProxy(EffectIsGuildBuffPropertyId, 1)]);
                if (isHarmful)
                    addProp.Invoke(propsList, [CreateInt32PropertyProxy(EffectIsHarmfulPropertyId, 1)]);
                if (isInstantaneous)
                    addProp.Invoke(propsList, [CreateInt32PropertyProxy(0x10000A46u, 1)]);
            }

            DateTime created = createdDateTime ?? DateTime.UtcNow;
            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectExpress")!, (m, _) => m.Name switch
            {
                "get_EffectId" => (int?)effectId,
                "get_EffectDid" => effectDid,
                "get_Duration" => duration,
                "get_ApplicationTimestamp" => applicationTimestamp,
                "get_AblativeReduction" => ablativeReduction,
                "get_CreatedDateTime" => created,
                "get_Properties" => propsList,
                _ => null
            });
            foreach (var h in _effectExpressHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
        }

        public async Task RaiseEffectUpdateDurationAsync(int effectId, int remainingSeconds, float originalDuration, bool isPaused)
        {
            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectUpdateDuration")!, (m, _) => m.Name switch
            {
                "get_EffectId" => effectId,
                "get_RemainingSeconds" => remainingSeconds,
                "get_OriginalDuration" => originalDuration,
                "get_IsPaused" => isPaused,
                _ => null
            });
            foreach (var h in _effectDurationHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
        }

        public async Task RaiseEffectAblativeUseAsync(int effectId, int damageAmount)
        {
            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectAblativeUse")!, (m, _) => m.Name switch
            {
                "get_EffectId" => effectId,
                "get_DamageAmount" => damageAmount,
                _ => null
            });
            foreach (var h in _effectAblativeHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
        }

        public async Task RaiseEffectSuppressAsync(int effectId)
        {
            foreach (var h in _effectSuppressHandlers)
                await (Task)h.DynamicInvoke(effectId)!;
        }

        public async Task RaiseEffectDialogAsync(int effectId, int effectDid, int effectSpellDid, float? duration)
        {
            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectDialog")!, (m, _) => m.Name switch
            {
                "get_EffectId" => effectId,
                "get_EffectDid" => effectDid,
                "get_EffectSpellDid" => effectSpellDid,
                "get_Duration" => duration,
                _ => null
            });
            foreach (var h in _effectDialogHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
        }

        public async Task RaiseLogoutAsync()
        {
            foreach (var h in _logoutHandlers)
                await (Task)h.DynamicInvoke()!;
            // Wait briefly for logout Task.Run profile reset to complete
            await Task.Delay(50).ConfigureAwait(false);
        }

        public async Task InvokeChatCommandAsync(string token, string rest)
        {
            if (!_chatHandlers.TryGetValue(token, out var del))
                throw new Exception($"No chat handler registered for /{token}");
            object cmd = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IChatCommand")!, (m, _) => m.Name switch
            {
                "get_Token" => token,
                "get_Rest" => rest,
                _ => null
            });
            await (Task)del.DynamicInvoke(cmd)!;
        }

        private object CreateSelfEntityProxy()
        {
            Type entityType = Sdk.GetType("VoK.Sdk.IEntity")!;
            return CreateProxy(entityType, (m, args) => m.Name switch
            {
                "get_InstanceId" => CharacterId,
                "get_IsDeleted" => false,
                "get_Name" => EntityName,
                "get_SpellPoints_Current" => (int?)SelfSpellPoints,
                "get_HitPoints_Current" => (int?)1200,
                "get_HitPoints_Max" => (int?)1200,
                "UpdateAsync" => Task.CompletedTask,
                "UpdateProperties" => RecordHydration((IEnumerable<uint>)args[0]!),
                "GetProperty" => GetSelfEntityProperty((uint)args[0]!),
                "get_InstanceProperties" => CreateSelfInstancePropertiesProxy(),
                _ => null
            });
        }

        private object CreateSelfInstancePropertiesProxy()
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object list = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;

            foreach (var kv in EntityDoubleProps)
                add.Invoke(list, [CreateDoublePropertyProxy(kv.Key, kv.Value)]);
            foreach (var kv in EntityFloatProps)
                add.Invoke(list, [CreateFloatPropertyProxy(kv.Key, kv.Value)]);
            foreach (var kv in EntityInt32Props)
                add.Invoke(list, [CreateInt32PropertyProxy(kv.Key, kv.Value)]);

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!, (m, args) => m.Name switch
            {
                "get_Properties" => list,
                "GetProperty" when args.Length == 1 => GetSelfEntityProperty((uint)args[0]!),
                _ => null
            });
        }

        private object CreateItemEntityProxy(MockItemEntity item)
        {
            Type entityType = Sdk.GetType("VoK.Sdk.IEntity")!;
            object? weenieColl = item.WeenieProps is not null ? CreateWeeniePropsProxy(item.WeenieProps) : null;
            object instProps = CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!, (m, args) => m.Name switch
            {
                "GetProperty" when args.Length == 1 && item.Int32Props.TryGetValue((uint)args[0]!, out int iv) => CreateInt32PropertyProxy((uint)args[0]!, iv),
                "GetInt32PropertyValue" when args.Length == 1 && item.Int32Props.TryGetValue((uint)args[0]!, out int iv2) => (int?)iv2,
                _ => null
            });

            return CreateProxy(entityType, (m, args) => m.Name switch
            {
                "get_InstanceId" => item.ItemIid,
                "get_IsDeleted" => item.IsDeleted,
                "get_WeenieId" => item.WeenieId,
                "get_WeenieName" => item.WeenieName,
                "get_Name" => item.Name,
                "get_WeeniePropertyCollection" => weenieColl,
                "get_InstanceProperties" => instProps,
                "UpdateProperties" => RecordItemHydration(item, (IEnumerable<uint>)args[0]!),
                "GetProperty" when args.Length == 1 && item.Int32Props.TryGetValue((uint)args[0]!, out int iv) => CreateInt32PropertyProxy((uint)args[0]!, iv),
                _ => null
            });
        }

        private static Task RecordItemHydration(MockItemEntity item, IEnumerable<uint> propIds)
        {
            item.HydrationHistory.Add(propIds.ToArray());
            return Task.CompletedTask;
        }

        private Task RecordHydration(IEnumerable<uint> propIds)
        {
            HydrationHistory.Add(propIds.ToArray());
            if (FailNextHydration)
            {
                FailNextHydration = false;
                return Task.FromException(new InvalidOperationException("Simulated hydration failure"));
            }
            return Task.CompletedTask;
        }

        private object? GetSelfEntityProperty(uint propId)
        {
            if (propId == DeathLifeStatePropertyId)
                return CreateInt32PropertyProxy(propId, LifeState);
            if (propId == DeathSoulStoneIdPropertyId)
                return null;
            if (EntityCorruptTimerProps.Contains(propId))
                return CreateStringPropertyProxy(propId, "CorruptTimer", "not-a-number");
            if (EntityDoubleProps.TryGetValue(propId, out double dv))
                return CreateDoublePropertyProxy(propId, dv);
            if (EntityFloatProps.TryGetValue(propId, out float fv))
                return CreateFloatPropertyProxy(propId, fv);
            if (EntityInt32Props.TryGetValue(propId, out int iv))
                return CreateInt32PropertyProxy(propId, iv);
            return null;
        }

        private object CreateWeeniePropsProxy(MockWeenieProps wp)
        {
            Type pcType = Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!;
            return CreateProxy(pcType, (m, args) =>
            {
                if (m.Name == "get_Name") return wp.Name;
                if (args.Length == 0) return null;
                uint pid = (uint)args[0]!;
                if (m.Name == "GetProperty" && m.IsGenericMethod)
                {
                    if (pid == ActionCooldownTimer1PropertyId && wp.CooldownTimer1 > 0)
                        return CreateUInt32PropertyProxy(pid, wp.CooldownTimer1);
                    if (pid == ActionCooldownTimer2PropertyId && wp.CooldownTimer2 > 0)
                        return CreateUInt32PropertyProxy(pid, wp.CooldownTimer2);
                    if (pid == ActionCooldownTimer3PropertyId && wp.CooldownTimer3 > 0)
                        return CreateUInt32PropertyProxy(pid, wp.CooldownTimer3);
                    if (wp.ThrowInvalidCastOnGenericGetProperty)
                        throw new InvalidCastException($"Simulated non-IUInt32Property cast failure for 0x{pid:X}");
                    return null;
                }
                return m.Name switch
                {
                    "GetPropertyIdProperty" => pid switch
                    {
                        0x100011AFu when wp.SpellDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellDid),
                        SpellMasterPropertyId when wp.SpellMasterDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellMasterDid),
                        0x10002CB1u when wp.SpellSelectorDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellSelectorDid),
                        UsageActionDidPropertyId when wp.UsageActionDid > 0 => CreateUInt32PropertyProxy(pid, wp.UsageActionDid),
                        EnhancementCellFeatPropertyId when wp.EnhancementCellFeatDid > 0 => CreateUInt32PropertyProxy(pid, wp.EnhancementCellFeatDid),
                        0x10001809u when wp.FeatBaseFeatDid > 0 => CreateUInt32PropertyProxy(pid, wp.FeatBaseFeatDid),
                        0x1000354Du when wp.GrantedSpellDid > 0 => CreateUInt32PropertyProxy(pid, wp.GrantedSpellDid),
                        0x10001D47u when wp.TogglePropertyName > 0 => CreateUInt32PropertyProxy(pid, wp.TogglePropertyName),
                        ActionCooldownTimer1PropertyId when !wp.ExposeTimersOnlyViaGenericGetProperty && wp.CooldownTimer1 > 0 => CreateUInt32PropertyProxy(pid, wp.CooldownTimer1),
                        ActionCooldownTimer2PropertyId when !wp.ExposeTimersOnlyViaGenericGetProperty && wp.CooldownTimer2 > 0 => CreateUInt32PropertyProxy(pid, wp.CooldownTimer2),
                        ActionCooldownTimer3PropertyId when !wp.ExposeTimersOnlyViaGenericGetProperty && wp.CooldownTimer3 > 0 => CreateUInt32PropertyProxy(pid, wp.CooldownTimer3),
                        FeatActivationCounterNamePropertyId when wp.ChargePropId > 0 => CreateUInt32PropertyProxy(pid, wp.ChargePropId),
                        _ => null
                    },
                    "GetArrayProperty" => pid switch
                    {
                        0x10000A8Du when wp.GrantedEffectDids is { Length: > 0 } => CreateOnSpellEffectsArrayProxy(wp.GrantedEffectDids),
                        0x10001D75u when wp.ExecutionEffectDids is { Length: > 0 } => CreateDirectEffectArrayProxy(0x10001D75u, wp.ExecutionEffectDids),
                        0x10000A1Cu when wp.UseEffectDids is { Length: > 0 } => CreateDirectEffectArrayProxy(0x10000A1Cu, wp.UseEffectDids),
                        0x100087D6u when wp.GrantedSpellsArrayDids is { Length: > 0 } => CreateDirectDidArrayProxy(0x100087D6u, wp.GrantedSpellsArrayDids),
                        0x100011ADu when wp.SpellArrayDids is { Length: > 0 } => CreateSpellArrayProxy(wp.SpellArrayDids),
                        0x10002CB2u when wp.SpellChoiceArrayDids is { Length: > 0 } => CreateDirectDidArrayProxy(0x10002CB2u, wp.SpellChoiceArrayDids),
                        _ => null
                    },
                    "GetBitFieldProperty" => pid switch
                    {
                        ActionTargetTypePropertyId when wp.TargetType != 0 => CreateBitFieldPropertyProxy(pid, wp.TargetType),
                        SpellMetamagicFlagsPropId when wp.SpellMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.SpellMetamagicFlags.Value),
                        FeatMetamagicFlagsPropId when wp.FeatMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.FeatMetamagicFlags.Value),
                        _ => null
                    },
                    "GetStringInfoProperty" => pid switch
                    {
                        0x100018AAu when !string.IsNullOrEmpty(wp.QualifiedName) => CreateStringInfoPropertyProxy(pid, wp.QualifiedName),
                        _ => null
                    },
                    "GetStringProperty" => pid switch
                    {
                        EffectNamePropertyId when !string.IsNullOrEmpty(wp.EffectName) => CreateStringPropertyProxy(pid, "Effect_Name", wp.EffectName),
                        WeenieNamePropertyId when !string.IsNullOrEmpty(wp.Name) => CreateStringPropertyProxy(pid, "Name", wp.Name),
                        _ => null
                    },
                    "GetDoublePropertyValue" => pid == ActionCooldownDuration1PropertyId && wp.CooldownDuration1 > 0.0 ? (double?)wp.CooldownDuration1 : null,
                    "GetInt32PropertyValue" => pid switch
                    {
                        ActionSpCostPropertyId when wp.SpCost > 0 => (int?)wp.SpCost,
                        ActionIsActivePropertyId when wp.IsActive => (int?)1,
                        0x10001AE5u when wp.IsToggle => (int?)1,
                        ActionIsHarmfulPropertyId when wp.IsHarmful => (int?)1,
                        EffectIsHarmfulPropertyId when wp.EffectIsHarmful => (int?)1,
                        0x10000A46u when wp.EffectIsInstantaneous => (int?)1,
                        EffectIsGuildBuffPropertyId when wp.IsGuildBuff => (int?)1,
                        _ => null
                    },
                    "GetProperty" => pid switch
                    {
                        0x100011AFu when wp.SpellDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellDid),
                        0x10002CB1u when wp.SpellSelectorDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellSelectorDid),
                        0x10001809u when wp.FeatBaseFeatDid > 0 => CreateUInt32PropertyProxy(pid, wp.FeatBaseFeatDid),
                        0x1000354Du when wp.GrantedSpellDid > 0 => CreateUInt32PropertyProxy(pid, wp.GrantedSpellDid),
                        0x10001D47u when wp.TogglePropertyName > 0 => CreateUInt32PropertyProxy(pid, wp.TogglePropertyName),
                        0x10000A8Du when wp.GrantedEffectDids is { Length: > 0 } => CreateOnSpellEffectsArrayProxy(wp.GrantedEffectDids),
                        0x10001D75u when wp.ExecutionEffectDids is { Length: > 0 } => CreateDirectEffectArrayProxy(0x10001D75u, wp.ExecutionEffectDids),
                        0x10000A1Cu when wp.UseEffectDids is { Length: > 0 } => CreateDirectEffectArrayProxy(0x10000A1Cu, wp.UseEffectDids),
                        0x100087D6u when wp.GrantedSpellsArrayDids is { Length: > 0 } => CreateDirectDidArrayProxy(0x100087D6u, wp.GrantedSpellsArrayDids),
                        0x100011ADu when wp.SpellArrayDids is { Length: > 0 } => CreateSpellArrayProxy(wp.SpellArrayDids),
                        0x10002CB2u when wp.SpellChoiceArrayDids is { Length: > 0 } => CreateDirectDidArrayProxy(0x10002CB2u, wp.SpellChoiceArrayDids),
                        0x100018AAu when !string.IsNullOrEmpty(wp.QualifiedName) => CreateStringInfoPropertyProxy(pid, wp.QualifiedName),
                        ActionIsActivePropertyId when wp.IsActive => CreateInt32PropertyProxy(pid, 1),
                        0x10001AE5u when wp.IsToggle => CreateInt32PropertyProxy(pid, 1),
                        ActionIsHarmfulPropertyId when wp.IsHarmful => CreateInt32PropertyProxy(pid, 1),
                        EffectIsHarmfulPropertyId when wp.EffectIsHarmful => CreateInt32PropertyProxy(pid, 1),
                        0x10000A46u when wp.EffectIsInstantaneous => CreateInt32PropertyProxy(pid, 1),
                        EffectIsGuildBuffPropertyId when wp.IsGuildBuff => CreateInt32PropertyProxy(pid, 1),
                        ActionTargetTypePropertyId when wp.TargetType != 0 => CreateBitFieldPropertyProxy(pid, wp.TargetType),
                        SpellMetamagicFlagsPropId when wp.SpellMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.SpellMetamagicFlags.Value),
                        FeatMetamagicFlagsPropId when wp.FeatMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.FeatMetamagicFlags.Value),
                        _ => null
                    },
                    _ => null
                };
            });
        }

        private object CreateOnSpellEffectsArrayProxy(int[] effectDids)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;

            foreach (int effDid in effectDids)
            {
                object entryChildren = Activator.CreateInstance(listType)!;
                add.Invoke(entryChildren, [CreateUInt32PropertyProxy(0x10000919u, unchecked((uint)effDid))]);
                object entryArr = CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, a) => m.Name switch
                {
                    "get_PropertyId" => 0x10000909u,
                    "get_Properties" => entryChildren,
                    "GetProperty" when a.Length == 1 && (uint)a[0]! == 0x10000919u => CreateUInt32PropertyProxy(0x10000919u, unchecked((uint)effDid)),
                    "GetPropertyIdProperty" when a.Length == 1 && (uint)a[0]! == 0x10000919u => CreateUInt32PropertyProxy(0x10000919u, unchecked((uint)effDid)),
                    _ => null
                });
                add.Invoke(outerList, [entryArr]);
            }

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => 0x10000A8Du,
                "get_Properties" => outerList,
                _ => null
            });
        }

        private object CreateDirectEffectArrayProxy(uint arrayPropId, int[] effectDids)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;
            foreach (int effDid in effectDids)
                add.Invoke(outerList, [CreateUInt32PropertyProxy(0x10000919u, unchecked((uint)effDid))]);

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => arrayPropId,
                "get_Properties" => outerList,
                _ => null
            });
        }

        private object CreateDirectDidArrayProxy(uint arrayPropId, uint[] dids)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;
            foreach (uint d in dids)
                add.Invoke(outerList, [CreateUInt32PropertyProxy(0x100011AFu, d)]);

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => arrayPropId,
                "get_Properties" => outerList,
                _ => null
            });
        }

        private object CreateStringInfoPropertyProxy(uint propId, string text) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IStringInfoProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_Text" => text,
                "GetText" => text,
                _ => null
            });

        private object CreateSpellArrayProxy(uint[] spellDids)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object outerList = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;
            foreach (uint sDid in spellDids)
                add.Invoke(outerList, [CreateUInt32PropertyProxy(0x100011AFu, sDid)]);

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => 0x100011ADu,
                "get_Properties" => outerList,
                _ => null
            });
        }

        private object CreateHotbarArray()
        {
            Type slotType = Sdk.GetType("VoK.Sdk.Ddo.IHotbarSlot")!;
            Array arr = Array.CreateInstance(slotType, HotbarSlots.Count);
            for (int i = 0; i < HotbarSlots.Count; i++)
            {
                var hs = HotbarSlots[i];
                object proxy = CreateProxy(slotType, (m, _) => m.Name switch
                {
                    "get_Bar" => hs.Bar,
                    "get_Slot" => hs.Slot,
                    "get_ShortcutType" => hs.ShortcutType,
                    "get_ReferenceDid" => hs.ReferenceDid,
                    "get_ItemIid" => hs.ItemIid,
                    "get_MetamagicsOn" => hs.MetamagicsOn,
                    "get_MetamagicsOff" => hs.MetamagicsOff,
                    _ => null
                });
                arr.SetValue(proxy, i);
            }
            return arr;
        }

        private object CreateActiveEffectsDict()
        {
            Type aeType = Sdk.GetType("VoK.Sdk.Ddo.IActiveEffect")!;
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type propListType = typeof(List<>).MakeGenericType(propType);
            Type dictType = typeof(Dictionary<,>).MakeGenericType(typeof(int), aeType);
            object dict = Activator.CreateInstance(dictType)!;
            MethodInfo add = dictType.GetMethod("Add")!;

            foreach (var kv in ActiveEffects)
            {
                var eff = kv.Value;
                object propsList = Activator.CreateInstance(propListType)!;
                MethodInfo addProp = propListType.GetMethod("Add")!;
                if (!string.IsNullOrEmpty(eff.Name))
                    addProp.Invoke(propsList, [CreateStringPropertyProxy(ActionNameStringInfoPropertyId, "Name", eff.Name)]);
                if (eff.IsGuildBuff)
                    addProp.Invoke(propsList, [CreateInt32PropertyProxy(EffectIsGuildBuffPropertyId, 1)]);

                object proxy = CreateProxy(aeType, (m, _) => m.Name switch
                {
                    "get_EffectId" => eff.EffectId,
                    "get_EffectDid" => eff.EffectDid,
                    "get_Duration" => eff.Duration,
                    "get_Expiration" => eff.Expiration,
                    "get_IsPaused" => eff.IsPaused,
                    "get_AblativeReduction" => 0,
                    "get_Created" => DateTime.UtcNow,
                    "get_Properties" => propsList,
                    _ => null
                });
                add.Invoke(dict, [kv.Key, proxy]);
            }
            return dict;
        }

        private object CreateSpellbooksList()
        {
            Type sbType = Sdk.GetType("VoK.Sdk.Ddo.ISpellbook")!;
            Type listType = typeof(List<>).MakeGenericType(sbType);
            object list = Activator.CreateInstance(listType)!;
            object sbProxy = CreateProxy(sbType, (m, _) => m.Name switch
            {
                "get_ClassDid" => 1u,
                "get_PreparedSpells" => (IReadOnlyCollection<uint>)PreparedSpells.ToArray(),
                "get_KnownSpells" => (IReadOnlyCollection<uint>)KnownSpells.ToArray(),
                _ => null
            });
            listType.GetMethod("Add")!.Invoke(list, [sbProxy]);
            return list;
        }

        private object CreateEnhancementTreesList(List<(string Name, List<uint> Dids)> source)
        {
            Type treeType = Sdk.GetType("VoK.Sdk.Ddo.IEnhancementTree")!;
            Type listType = typeof(List<>).MakeGenericType(treeType);
            object list = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;
            foreach (var (name, dids) in source)
            {
                uint[] snap = dids.ToArray();
                object proxy = CreateProxy(treeType, (m, _) => m.Name switch
                {
                    "get_Name" => name,
                    "get_SelectedEnhancements" => (IReadOnlyCollection<uint>)snap,
                    _ => null
                });
                add.Invoke(list, [proxy]);
            }
            return list;
        }

        private object CreateCharacterBuildTask()
        {
            Type charType = Sdk.GetType("VoK.Sdk.Ddo.ICharacter")!;
            object charProxy = CreateProxy(charType, (m, _) => m.Name switch
            {
                "get_Id" => CharacterId,
                "get_Name" => FallbackCharacterName,
                "get_Properties" => CreateFeatCollectionProxy(CharacterFeatDids),
                _ => null
            });
            MethodInfo fromResult = typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(charType);
            return fromResult.Invoke(null, [charProxy])!;
        }

        private object CreateFeatCollectionProxy(IEnumerable<uint> featDids)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type listType = typeof(List<>).MakeGenericType(propType);
            object list = Activator.CreateInstance(listType)!;
            MethodInfo add = listType.GetMethod("Add")!;

            // Put feats inside an IArrayProperty for GrantedFeatArrayPropertyId (0x10001510)
            object innerList = Activator.CreateInstance(listType)!;
            foreach (uint did in featDids)
                add.Invoke(innerList, [CreateUInt32PropertyProxy(GrantedFeatPropertyId, did)]);

            object arrProp = CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => GrantedFeatArrayPropertyId,
                "get_Properties" => innerList,
                _ => null
            });
            add.Invoke(list, [arrProp]);

            if (CharacterBuildSpellDids.Count > 0)
            {
                object spellList = Activator.CreateInstance(listType)!;
                foreach (uint sDid in CharacterBuildSpellDids)
                    add.Invoke(spellList, [CreateUInt32PropertyProxy(0x100012E8u, sDid)]);

                object spellArrProp = CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IArrayProperty")!, (m, _) => m.Name switch
                {
                    "get_PropertyId" => 0x10001529u,
                    "get_Properties" => spellList,
                    _ => null
                });
                add.Invoke(list, [spellArrProp]);
            }

            return CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IPropertyCollection")!, (m, _) => m.Name switch
            {
                "get_Properties" => list,
                _ => null
            });
        }

        private object CreateBitFieldPropertyProxy(uint propId, long rawMask) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IBitFieldProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_RawValue" => (long?)rawMask,
                "get_Value" => (object)rawMask,
                _ => null
            });

        private object CreateUInt32PropertyProxy(uint propId, uint value) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IUInt32Property")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_UInt32Value" => (uint?)value,
                "get_Value" => (object)value,
                _ => null
            });

        private object CreateInt32PropertyProxy(uint propId, int value) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IInt32Property")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_Int32Value" => (int?)value,
                "get_Value" => (object)value,
                _ => null
            });

        private object CreateDoublePropertyProxy(uint propId, double value) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IDoubleProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_PropertyName" => EntityDoublePropNames.TryGetValue(propId, out var customName)
                    ? customName
                    : $"CooldownTimer_0x{propId:X8}",
                "get_DoubleValue" => (double?)value,
                "get_Value" => (object)value,
                _ => null
            });

        private object CreateFloatPropertyProxy(uint propId, float value) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IFloatProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_FloatValue" => (float?)value,
                "get_Value" => (object)value,
                _ => null
            });

        private object CreateStringPropertyProxy(uint propId, string propName, string value) =>
            CreateProxy(Sdk.GetType("VoK.Sdk.Properties.IStringProperty")!, (m, _) => m.Name switch
            {
                "get_PropertyId" => propId,
                "get_PropertyName" => propName,
                "get_StringValue" => value,
                "get_Value" => (object)value,
                _ => null
            });

        private static object CreateRegistrarProxy(Type registrarType, List<Delegate> target) =>
            CreateProxy(registrarType, (m, args) =>
            {
                if (m.Name == "AddHandler" && args.Length == 1 && args[0] is Delegate d)
                    target.Add(d);
                return null;
            });

        private static object CreateKeyedRegistrarProxy(Type registrarType, Dictionary<string, Delegate> target) =>
            CreateProxy(registrarType, (m, args) =>
            {
                if (m.Name == "AddHandler" && args.Length == 2 && args[0] is string key && args[1] is Delegate d)
                    target[key] = d;
                return null;
            });

        public static object CreateProxyPublic(Type iface, Func<MethodInfo, object?[], object?> handler) =>
            CreateProxy(iface, handler);

        private static object CreateProxy(Type iface, Func<MethodInfo, object?[], object?> handler)
        {
            MethodInfo create = typeof(DispatchProxy).GetMethod("Create", Type.EmptyTypes)!.MakeGenericMethod(iface, typeof(CallbackProxy));
            var proxy = (CallbackProxy)create.Invoke(null, null)!;
            proxy.Handler = handler;
            return proxy;
        }
    }

    public class CallbackProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object?>? Handler;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null) return null;
            return Handler?.Invoke(targetMethod, args ?? Array.Empty<object?>());
        }
    }

    private sealed class IsolatedPluginAlc : AssemblyLoadContext
    {
        private readonly string _sdkDllPath;

        public IsolatedPluginAlc(string sdkDllPath, bool isCollectible = true)
            : base(isCollectible: isCollectible)
        {
            _sdkDllPath = sdkDllPath;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, "VoK.Sdk", StringComparison.OrdinalIgnoreCase))
                return LoadFromAssemblyPath(_sdkDllPath);
            if (!string.IsNullOrEmpty(assemblyName.Name))
            {
                string nextToSdk = Path.Combine(Path.GetDirectoryName(_sdkDllPath)!, assemblyName.Name + ".dll");
                if (File.Exists(nextToSdk))
                    return LoadFromAssemblyPath(nextToSdk);
                if (OperatingSystem.IsWindows())
                {
                    string dh5Current = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "DungeonHelper",
                        "current",
                        assemblyName.Name + ".dll");
                    if (File.Exists(dh5Current))
                        return LoadFromAssemblyPath(dh5Current);
                }
            }
            return null;
        }
    }

    // Minimal Windows WinVerifyTrust P/Invoke (only executed when OperatingSystem.IsWindows()).
    private static int WinVerifyTrustFile(string filePath)
    {
        Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(filePath)
        };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,
                fdwRevocationChecks = 0,
                dwUnionChoice = 1,
                pFile = pFile,
                dwStateAction = 1,
                dwProvFlags = 0x00000010
            };
            int result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.dwStateAction = 2;
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            Marshal.FreeHGlobal(pFile);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [In] ref Guid pgActionID, [In, Out] ref WinTrustData pWVTData);
}
