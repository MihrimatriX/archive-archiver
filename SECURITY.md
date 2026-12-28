# Güvenlik / Security

## Bir açık bulduysan

Lütfen herkese açık bir issue açma. [Özel bildirim formunu](https://github.com/MihrimatriX/archive-archiver/security/advisories/new) kullan; yazdıklarını yalnızca proje sahibi görür. Şunları yazman yeterli:

- hangi sürüm (Ayarlar › Hakkında)
- ne yapınca ne oluyor, mümkünse örnek bir dosya adı ya da dosya
- sence en kötü ne olabilir

Düzeltmeler yalnızca [son sürüme](https://github.com/MihrimatriX/archive-archiver/releases/latest) yapılır.

## İndirdiğin exe'yi doğrulama

v1.5.0'dan itibaren her exe'nin, bu deponun GitHub Actions akışında derlendiğini gösteren imzalı bir kaydı vardır. [GitHub CLI](https://cli.github.com) ile:

```powershell
gh attestation verify .\Arsivci-1.5.0-win-x64.exe --repo MihrimatriX/archive-archiver
```

## Reporting a vulnerability

Please don't open a public issue. Use the [private report form](https://github.com/MihrimatriX/archive-archiver/security/advisories/new); only the maintainer sees it. Include the version, the steps, and what you think the impact is. Only the latest release gets fixes.

From v1.5.0 on, every exe has a signed record of the workflow that built it; the command above checks it.
