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

        // Confirm Buff #1 via OnHotbarUsage -> advance past animation/GCD -> Buff #2 (Displacement) fires automatically from ONE press!
        await mock.RaiseHotbarUsageAsync(0, 0, 0x70001001u);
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
        public string? EffectName { get; set; }
        public uint SpellMasterDid { get; set; }
        public uint UsageActionDid { get; set; }
        public uint EnhancementCellFeatDid { get; set; }
        public uint CooldownTimer1 { get; set; }
        public double CooldownDuration1 { get; set; }
        public uint ChargePropId { get; set; }
        public int SpCost { get; set; }
        public bool IsActive { get; set; }
        public bool IsToggle { get; set; }
        public bool IsHarmful { get; set; }
        public bool EffectIsHarmful { get; set; }
        public bool IsGuildBuff { get; set; }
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
        public int GetActiveEffectsCallCount;
        public int GetHotbarMapCallCount;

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
        public readonly Dictionary<uint, int> EntityInt32Props = new();
        public readonly Dictionary<uint, MockWeenieProps> WeenieProps = new();
        public readonly List<MockHotbarSlot> HotbarSlots = new();
        public readonly Dictionary<int, MockActiveEffect> ActiveEffects = new();
        public readonly List<uint> PreparedSpells = new();
        public readonly List<uint> KnownSpells = new();
        public readonly List<(string Name, List<uint> Dids)> Enhancements = new();
        public readonly List<(string Name, List<uint> Dids)> DestinyTrees = new();
        public readonly List<(string Name, List<uint> Dids)> ReaperTrees = new();
        public readonly List<uint> CharacterFeatDids = new();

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
                    Type entityType = Sdk.GetType("VoK.Sdk.IEntity")!;
                    return typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(entityType).Invoke(null, [CreateSelfEntityProxy()])!;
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

        public async Task RaiseHotbarUsageAsync(uint bar, uint slot, uint refDid)
        {
            Type slotType = Sdk.GetType("VoK.Sdk.Ddo.IHotbarSlot")!;
            object proxy = CreateProxy(slotType, (m, _) => m.Name switch
            {
                "get_Bar" => bar,
                "get_Slot" => slot,
                "get_ReferenceDid" => refDid,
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

        public async Task RaiseEffectExpressAsync(int effectId, int effectDid, float? duration, string? name = null, bool isGuildBuff = false)
        {
            Type propType = Sdk.GetType("VoK.Sdk.Properties.IProperty")!;
            Type propListType = typeof(List<>).MakeGenericType(propType);
            object? propsList = null;
            if (!string.IsNullOrEmpty(name) || isGuildBuff)
            {
                propsList = Activator.CreateInstance(propListType)!;
                MethodInfo addProp = propListType.GetMethod("Add")!;
                if (!string.IsNullOrEmpty(name))
                    addProp.Invoke(propsList, [CreateStringPropertyProxy(ActionNameStringInfoPropertyId, "Name", name)]);
                if (isGuildBuff)
                    addProp.Invoke(propsList, [CreateInt32PropertyProxy(EffectIsGuildBuffPropertyId, 1)]);
            }

            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectExpress")!, (m, _) => m.Name switch
            {
                "get_EffectId" => (int?)effectId,
                "get_EffectDid" => effectDid,
                "get_Duration" => duration,
                "get_CreatedDateTime" => DateTime.UtcNow,
                "get_Properties" => propsList,
                _ => null
            });
            foreach (var h in _effectExpressHandlers)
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
                "UpdateProperties" => RecordHydration((IEnumerable<uint>)args[0]!),
                "GetProperty" => GetSelfEntityProperty((uint)args[0]!),
                "get_InstanceProperties" => CreateFeatCollectionProxy(Array.Empty<uint>()),
                _ => null
            });
        }

        private Task RecordHydration(IEnumerable<uint> propIds)
        {
            HydrationHistory.Add(propIds.ToArray());
            return Task.CompletedTask;
        }

        private object? GetSelfEntityProperty(uint propId)
        {
            if (propId == DeathLifeStatePropertyId)
                return CreateInt32PropertyProxy(propId, LifeState);
            if (propId == DeathSoulStoneIdPropertyId)
                return null;
            if (EntityDoubleProps.TryGetValue(propId, out double dv))
                return CreateDoublePropertyProxy(propId, dv);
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
                return m.Name switch
                {
                    "GetPropertyIdProperty" => pid switch
                    {
                        SpellMasterPropertyId when wp.SpellMasterDid > 0 => CreateUInt32PropertyProxy(pid, wp.SpellMasterDid),
                        UsageActionDidPropertyId when wp.UsageActionDid > 0 => CreateUInt32PropertyProxy(pid, wp.UsageActionDid),
                        EnhancementCellFeatPropertyId when wp.EnhancementCellFeatDid > 0 => CreateUInt32PropertyProxy(pid, wp.EnhancementCellFeatDid),
                        ActionCooldownTimer1PropertyId when wp.CooldownTimer1 > 0 => CreateUInt32PropertyProxy(pid, wp.CooldownTimer1),
                        FeatActivationCounterNamePropertyId when wp.ChargePropId > 0 => CreateUInt32PropertyProxy(pid, wp.ChargePropId),
                        _ => null
                    },
                    "GetBitFieldProperty" => pid switch
                    {
                        ActionTargetTypePropertyId when wp.TargetType != 0 => CreateBitFieldPropertyProxy(pid, wp.TargetType),
                        SpellMetamagicFlagsPropId when wp.SpellMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.SpellMetamagicFlags.Value),
                        FeatMetamagicFlagsPropId when wp.FeatMetamagicFlags.HasValue => CreateBitFieldPropertyProxy(pid, wp.FeatMetamagicFlags.Value),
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
                        ActionIsHarmfulPropertyId when wp.IsHarmful => (int?)1,
                        EffectIsHarmfulPropertyId when wp.EffectIsHarmful => (int?)1,
                        EffectIsGuildBuffPropertyId when wp.IsGuildBuff => (int?)1,
                        _ => null
                    },
                    "GetProperty" => pid switch
                    {
                        ActionIsActivePropertyId when wp.IsActive => CreateInt32PropertyProxy(pid, 1),
                        ActionIsHarmfulPropertyId when wp.IsHarmful => CreateInt32PropertyProxy(pid, 1),
                        EffectIsHarmfulPropertyId when wp.EffectIsHarmful => CreateInt32PropertyProxy(pid, 1),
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
                "get_DoubleValue" => (double?)value,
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
