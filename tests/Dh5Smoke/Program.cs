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
    private const string ExpectedPluginId = "7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61";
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

        object MakeBuff(string id, string name, int cat, int bar, int slot, uint actionDid, int[]? effDids = null)
        {
            object catEnum = Enum.ToObject(buffCatType, cat);
            return Activator.CreateInstance(buffDefType, [id, name, catEnum, bar, slot, actionDid, effDids, 0.0, 0.0, true])!;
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
        Assert(hydrated.Contains(timerPropDeathWard), "Wave 2 must hydrate configured buff cooldown timer 0x10001DCA ref");
        Assert(hydrated.Contains(chargePropDisplacement), "Wave 2 must hydrate configured buff charge counter 0x10002253 ref");
        Assert(mock.CharacterNameAsyncCalls >= 1, "Wave 2 must launch GetCurrentCharacterNameAsync when entity.Name is blank");
        Pass("Batched 2-Wave async scan: Wave 1 concurrency barrier + Wave 2 single UpdateProperties (LifeState, SoulStone, 0x10001DCA, 0x10002253)");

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

        // Second press casts #2 (Displacement)
        object castRes2 = castNext.Invoke(engine, [null, false])!;
        Assert((bool)castRes2.GetType().GetField("Item1")!.GetValue(castRes2)!, "Cast #2 (Displacement) must succeed");
        Assert(mock.HotbarInvokes.Last() == (0u, 1u, mock.CharacterId), "Cast #2 must invoke Bar 1 Slot 2");

        // Interrupt simulation (Bug #5): advance clock just past 2.2s grace (2.5s < 12.0s speculative KnownCooldownSeconds)
        // without Death Ward landing -> speculative CD clears and Death Ward immediately re-queues as Missing & Ready!
        clockOffsetProp.SetValue(engine, 2.5);
        evalNow.Invoke(engine, null);
        object snapAfterInterrupt = getHud.Invoke(engine, null)!;
        object primaryAfterInterrupt = snapAfterInterrupt.GetType().GetProperty("PrimaryItem")!.GetValue(snapAfterInterrupt)!;
        Assert(GetQueueItemBuffId(primaryAfterInterrupt) == "death-ward", "Interrupted cast must re-queue Death Ward right after 2.2s grace");
        Assert(GetQueueItemReadinessName(primaryAfterInterrupt) == "Ready",
            $"Interrupted Death Ward must be Ready (not locked out by 12s speculative CD), got '{GetQueueItemReadinessName(primaryAfterInterrupt)}'");
        Pass("Simultaneous multi-buff queue, InvokeHotbar null-target retry, 2.2s grace advance #1->#2, and interrupt re-queue (speculative CD cleared)");

        // --- G. Server Cooldown (IDoubleProperty vs GetServerTimestamp) & 0x10002253 0-Charge Skip-to-Ready ---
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
        mock.ActiveEffects.Clear();
        mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Expiration = DateTime.UtcNow.AddMinutes(5) };
        mock.ActiveEffects[102] = new MockActiveEffect { EffectId = 102, EffectDid = 0x55000002, Name = "Displacement", Expiration = DateTime.UtcNow.AddMinutes(3) };
        mock.ActiveEffects[103] = new MockActiveEffect { EffectId = 103, EffectDid = 0x55000003, Name = "Haste", Expiration = DateTime.UtcNow.AddMinutes(2) };
        await (Task)tickOnce.Invoke(engine, null)!;

        object snapUnarmed = getHud.Invoke(engine, null)!;
        Assert(!(bool)snapUnarmed.GetType().GetProperty("Visible")!.GetValue(snapUnarmed)!, "HUD must auto-hide when all Core/Opt active and PreFight unarmed");
        Assert(((Array)snapUnarmed.GetType().GetProperty("Queue")!.GetValue(snapUnarmed)!).Length == 0, "PreFight must stay silent when unarmed");

        await mock.InvokeChatCommandAsync("bb", "prep");
        object snapArmed = getHud.Invoke(engine, null)!;
        Assert((bool)snapArmed.GetType().GetProperty("PreFightArmed")!.GetValue(snapArmed)!, "/bb prep must arm PreFight");
        Assert((bool)snapArmed.GetType().GetProperty("Visible")!.GetValue(snapArmed)!, "HUD must become visible when armed with missing PreFight buff");
        Assert(GetQueueItemBuffId(snapArmed.GetType().GetProperty("PrimaryItem")!.GetValue(snapArmed)!) == "tensers", "Primary must be Tenser's Transformation when PreFight armed");

        mock.ActionInvokes.Clear();
        await mock.InvokeChatCommandAsync("bb", "cast");
        Assert(mock.ActionInvokes.Contains((prepActionDid, mock.CharacterId)), "/bb cast must cast armed PreFight buff");
        Pass("PreFight silent when unarmed (AutoHide), active & castable when armed via /bb prep");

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
        mock.ActiveEffects[206] = new MockActiveEffect { EffectId = 206, EffectDid = harmfulFakeDwDid, Name = "", Expiration = DateTime.UtcNow.AddSeconds(30) };
        await (Task)tickOnce.Invoke(engine, null)!;
        object snapWithHarmfulDw = getHud.Invoke(engine, null)!;
        Assert(GetQueueItemById(snapWithHarmfulDw, "death-ward") is not null,
            "0x10000A49 Effect_IsHarmful==1 debuff must NOT satisfy watched Death Ward buff");
        mock.ActiveEffects.Remove(205);
        mock.ActiveEffects.Remove(206);
        mock.ActiveEffects[101] = new MockActiveEffect { EffectId = 101, EffectDid = 0x55000001, Name = "Death Ward", Expiration = DateTime.UtcNow.AddMinutes(5) };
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

        // Release key, then fresh rising-edge KeyDown -> fires exactly 1 cast; held repeat KeyDown -> ignored!
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 1, $"Expected exactly 1 cast on rising-edge KeyDown, got {mock.HotbarInvokes.Count}");
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 1, "Repeated KeyDown without KeyUp must be ignored (rising-edge only)");

        // 5. After KeyUp + dedupe window, next KeyDown casts #2 (Displacement)
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: false);
        clockOffsetProp.SetValue(engine, 12.5);
        await mock.RaiseSdkKeyAsync(0x42, ctrl: true, shift: true, alt: false, win: false, isDown: true);
        Assert(mock.HotbarInvokes.Count == 2, "Second press after KeyUp must cast next ready buff (#2)");
        Pass("Pure-managed 8-arg HotKeyEventArgs: Win+Key/KeyUp rejection, lock-free capture, post-capture repeat suppression & rising-edge dispatch");

        // --- L. Chat Commands (/bb & /buffbot) ---
        mock.ChatMessages.Clear();
        await mock.InvokeChatCommandAsync("bb", "status");
        await mock.InvokeChatCommandAsync("bb", "town");
        await mock.InvokeChatCommandAsync("bb", "hud strip");
        await mock.InvokeChatCommandAsync("bb", "theme cannith");
        await mock.InvokeChatCommandAsync("bb", "snooze");
        await mock.InvokeChatCommandAsync("bb", "snooze clear");
        await mock.InvokeChatCommandAsync("buffbot", "help");
        Assert(mock.ChatMessages.Count >= 7, $"Expected >= 7 chat responses, got {mock.ChatMessages.Count}");
        object afterCmds = readSettings.Invoke(engine, null)!;
        Assert(settingsType.GetProperty("Theme")!.GetValue(afterCmds)!.ToString() == "CannithArcane", "/bb theme cannith must switch theme");
        Assert(settingsType.GetProperty("HudStyle")!.GetValue(afterCmds)!.ToString() == "ChipStrip", "/bb hud strip must switch to ChipStrip");
        Pass("Chat commands (/bb & /buffbot: status, town, hud, theme, snooze, help)");

        // --- M. Character-Swap (Direct CharA -> Blank CharB) & Logout Isolation ---
        int epochBeforeSwap = (int)sessionEpochProp.GetValue(engine)!;
        mock.CharacterId = 0x20000002UL;
        mock.EntityName = "";
        mock.FallbackCharacterName = ""; // Blank CharB name on first tick after swap!
        await (Task)tickOnce.Invoke(engine, null)!;

        int epochAfterSwap = (int)sessionEpochProp.GetValue(engine)!;
        Assert(epochAfterSwap > epochBeforeSwap, "Direct CharA -> blank CharB swap must increment SessionEpoch");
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
    }

    private sealed class MockHotbarSlot
    {
        public uint Bar { get; set; }
        public uint Slot { get; set; }
        public uint ShortcutType { get; set; }
        public uint ReferenceDid { get; set; }
        public ulong ItemIid { get; set; }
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

        // Wave 1 concurrency barrier
        public bool EnableWave1Barrier;
        public bool Wave1BothStartedConcurrently;
        private int _wave1Entered;
        private TaskCompletionSource<bool>? _wave1Gate;

        public readonly List<uint[]> HydrationHistory = new();
        public int CharacterNameAsyncCalls;
        public readonly List<(uint Bar, uint Slot, ulong? Target)> HotbarInvokes = new();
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
        private readonly List<Delegate> _effectDialogHandlers = new();
        private readonly List<Delegate> _hotbarUsageHandlers = new();
        private readonly List<Delegate> _keyDownHandlers = new();
        private readonly List<Delegate> _keyUpHandlers = new();
        private readonly List<Delegate> _loginHandlers = new();
        private readonly List<Delegate> _logoutHandlers = new();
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
                    return CreateHotbarArray();
                case "GetActiveEffects":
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
            "get_OnEffectDialog" => CreateRegistrarProxy(m.ReturnType, _effectDialogHandlers),
            "get_OnHotbarUsage" => CreateRegistrarProxy(m.ReturnType, _hotbarUsageHandlers),
            "get_KeyDown" => CreateRegistrarProxy(m.ReturnType, _keyDownHandlers),
            "get_KeyUp" => CreateRegistrarProxy(m.ReturnType, _keyUpHandlers),
            "get_OnLogin" => CreateRegistrarProxy(m.ReturnType, _loginHandlers),
            "get_OnLogout" => CreateRegistrarProxy(m.ReturnType, _logoutHandlers),
            "get_OnChatCommand" => CreateKeyedRegistrarProxy(m.ReturnType, _chatHandlers),
            _ => null
        };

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

        public async Task RaiseEffectExpressAsync(int effectId, int effectDid, float? duration)
        {
            object proxy = CreateProxy(Sdk.GetType("VoK.Sdk.Ddo.IEffectExpress")!, (m, _) => m.Name switch
            {
                "get_EffectId" => (int?)effectId,
                "get_EffectDid" => effectDid,
                "get_Duration" => duration,
                "get_CreatedDateTime" => DateTime.UtcNow,
                _ => null
            });
            foreach (var h in _effectExpressHandlers)
                await (Task)h.DynamicInvoke(proxy)!;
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
                    "GetBitFieldProperty" => pid == ActionTargetTypePropertyId && wp.TargetType != 0
                        ? CreateBitFieldPropertyProxy(pid, wp.TargetType)
                        : null,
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
