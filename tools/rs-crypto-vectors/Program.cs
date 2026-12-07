// RS-H33b vector runner (item 3 of RS-H33B_BRIEF.md).
//
// Reads the flat vector file `tools/rs-crypto-vectors/check.py` generates
// (Wycheproof ECDSA secp256r1 SHA-256 IEEE P1363 verification vectors,
// fetched at run time — no key material is committed) and prints, per row,
// the verdict the UNCHANGED production C# acceptance path reaches:
// `ECDsa.ImportFromPem` plus `ECDsa.VerifyData` with SHA-256 and
// `DSASignatureFormat.IeeeP1363FixedFieldConcatenation` — the exact calls
// `JoinTokens.Verify` makes (`JoinTokens.cs:150-173`, catch-all: any
// verification exception is the single null verdict). Key-load refusals are
// reported by their .NET exception class, exactly like rs-identity-oracle.
//
//     dotnet run --project tools/rs-crypto-vectors -- <vectors.json>
using System.Security.Cryptography;
using System.Text.Json;

string path = args.Length > 0
    ? args[0]
    : throw new ArgumentException("usage: rs-crypto-vectors <vectors.json>");
using var doc = JsonDocument.Parse(File.ReadAllText(path));
var results = new List<object>();
foreach (var row in doc.RootElement.GetProperty("rows").EnumerateArray())
{
    int tcId = row.GetProperty("tcId").GetInt32();
    string pem = row.GetProperty("pem").GetString()!;
    byte[] msg = Convert.FromHexString(row.GetProperty("msgHex").GetString()!);
    string sigHex = row.GetProperty("sigHex").GetString()!;
    ECDsa? key = null;
    string? keyError = null;
    try
    {
        key = ECDsa.Create();
        key.ImportFromPem(pem);
    }
    catch (Exception e)
        when (e is CryptographicException or FormatException or IOException or ArgumentException)
    {
        // The same refusal classes the identity path reports.
        keyError = e.GetType().Name;
    }
    string outcome;
    if (keyError is not null)
    {
        outcome = "key-error";
    }
    else
    {
        using (key)
        {
            // JoinTokens.Verify's catch-all: every verification failure —
            // including the wrong-length signature the fixed-field format
            // refuses — is the single rejected verdict.
            try
            {
                bool ok = key!.VerifyData(
                    msg,
                    Convert.FromHexString(sigHex),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                outcome = ok ? "accepted" : "rejected";
            }
            catch
            {
                outcome = "rejected";
            }
        }
    }
    results.Add(new { tcId, outcome, keyError });
}
Console.WriteLine(JsonSerializer.Serialize(results));