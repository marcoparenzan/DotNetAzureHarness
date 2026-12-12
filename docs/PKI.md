# DotNetAzureHarness.Pki

A local PKI in pure .NET: certificate authorities, client certificates, signing requests, chain validation, PEM and signed payloads.
**No package dependencies**, no openssl, no Azure call. It moved here from AzureIoTShipyard (`AzureIoT.Pki`) on 2026-12-12; what
is specific to Azure IoT stayed there.

```csharp
using var ca = CertificateAuthority.Create("Lab CA");
using var client = ca.IssueCredential("client-01");           // key + certificate, 30 days
client.Save("client-key.pem", "client-cert.pem", "client-chain.pem");

var check = ChainValidator.Validate(client.Certificate, [ca.Certificate]);
```

| Type | What it does |
|---|---|
| `CertificateAuthority` | `Create`, `FromPem`, `LoadOrCreate(dir, cn)` (`ca.pem`, `ca-key.pem`; an existing CA is never regenerated), `IssueCredential`, `IssueClientCertificate`, `IssueVerificationCertificate` (proof of possession) |
| `ClientCredential` | `CreateSelfSigned`, `FromPem`, `Save`, `WithPrivateKey`, `ChainPem` |
| `SigningRequest` | P-384 key + PKCS#10 request; `Base64Der`, `Save`, `IsValidFor`, `Bind` |
| `ChainValidator` | explicit trust anchors only; optional online CRL (fail closed); `ToleratedLeafExtensions` accepts named non-standard critical extensions on the leaf |
| `CertificateSummary` | subject, issuer, validity, days left, thumbprints |
| `Pem`, `EcKeys` | PEM in LF without BOM; P-384 keys |
| `Payload.SignedPayload`, `Payload.PayloadStore` | sign and verify a file (ECDSA P-384 / SHA-384); install with trial and roll back |

## Choices

- ECC P-384, ECDSA SHA-384.
- CA: BasicConstraints CA=true and KeyUsage KeyCertSign + CrlSign (critical), SubjectKeyIdentifier; 1825 days, starting one day back.
- Client leaf: BasicConstraints CA=false and KeyUsage DigitalSignature (critical), EKU clientAuth, random 128-bit serial; starts 5 minutes back and never outlives its CA.
- Common names are built with `X500DistinguishedNameBuilder`, so a comma does not add an attribute.

## Verified

- 21 offline tests.
- The same code was verified live in AzureIoTShipyard before the move: DPS accepted its CA and verification certificates, and it validated certificates issued by Azure Device Registry (online CRL included).
