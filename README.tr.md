[English](README.md) | Türkçe

# FieldHandover.Core

.NET 10 için çevrimdışı öncelikli ekipman zimmet (handover) uzlaştırma kütüphanesi.

## Problem & Tasarım Gerekçesi

Saha cihazları bağlantısız durumdayken ekipman çıkışlarını ve iadelerini kaydeder, sonra senkronize eder. Bu nedenle iki cihaz, birbirinin olayını görmeden aynı ekipman için çıkış (check-out) kaydı oluşturabilir.

Last-Write-Wins (LWW) yaklaşımında en yeni zaman damgalı olay durumu ezer. Önceki zimmetli sessizce silinir: sistem tek bir zimmetli bildirirken iki kişi ekipmanın kendisinde olduğuna inanır ve tutarsızlığı işaretleyen hiçbir şey yoktur. Cihaz saat kayması "son" yazmayı keyfi hale getirdiği için sonuç ayrıca tekrarlanabilir de değildir.

Bu kütüphane üzerine yazmayı önler:

- Her olay, `EventId` ile anahtarlanan yalnızca-ekleme (append-only) bir günlükte tutulur. Hiçbir şey düzenlenmez veya silinmez.
- Mevcut zimmetliyle çelişen ikinci bir çıkış onun yerini almaz. Ekipman `ConflictPending` durumuna geçer ve çakışan olaylar bir `ConflictCase` içinde saklanır.
- `ConflictPending` durumundayken sonraki çıkış ve iadeler vakaya eklenir ve durumu değiştirmez.
- Yetkili bir operatör vakayı açıkça çözer: kazanan çıkışı seçer ya da vakayı iptal eder.

Ekipmanın kimde olduğuna zaman damgası sırası değil, bir kişi karar verir.

## Durum Makinesi

Durumlar: `Available`, `CheckedOut`, `ConflictPending`, `Maintenance`. Yeni bir ekipman kaydı `Available` olarak başlar.

| Mevcut durum | Olay | Sonuç |
|---|---|---|
| Available | CheckOut | CheckedOut (zimmetli = RecipientId) |
| Available | SendToMaintenance | Maintenance |
| Available | Return, ConflictResolved | Yok sayılır |
| Available | ReturnFromMaintenance | `HandoverDomainException` |
| CheckedOut | Return | Available |
| CheckedOut | CheckOut, aynı cihaz ve aynı RecipientId | Yok sayılır |
| CheckedOut | CheckOut, farklı cihaz veya farklı RecipientId | ConflictPending |
| CheckedOut | SendToMaintenance | `HandoverDomainException` |
| CheckedOut | ReturnFromMaintenance | `HandoverDomainException` |
| ConflictPending | CheckOut, Return | Çakışma listesine eklenir, durum değişmez |
| ConflictPending | WinningEventId içeren ConflictResolved | CheckedOut (zimmetli = kazanan olayın RecipientId'si) |
| ConflictPending | WinningEventId içermeyen ConflictResolved | Available |
| ConflictPending | SendToMaintenance, ReturnFromMaintenance | `HandoverDomainException` |
| Maintenance | ReturnFromMaintenance | Available |
| Maintenance | CheckOut, Return | `HandoverDomainException` |
| Maintenance | SendToMaintenance | Yok sayılır |

Listelenmeyen her kombinasyon durumu değiştirmeden yok sayılır. `WinningEventId` değeri aktif vakadaki bir `CheckOut` olayına karşılık gelmeyen bir `ConflictResolved` olayı yok sayılır ve çakışma açık kalır.

## Uzlaştırma & Çakışma Kuralları

- İdempotentlik: `EventId` değeri depoda zaten bulunan bir olay atlanır. Bir toplu gönderimi (batch) yeniden göndermenin etkisi yoktur.
- Sıralama: her batch, uygulanmadan önce `OccurredAtUtc` değerine göre, eşitlikte `EventId` (ordinal) ile sıralanır.
- Reddedilen olaylar: istisna fırlatan bir olay depolanmaz; böylece düzeltilip yeniden gönderilebilir. Aynı batch içinde istisnadan önce uygulanan olaylar uygulanmış kalır; sonrakiler işlenmez.
- Aynı cihaz, aynı alıcı: aynı `DeviceId` ve aynı `RecipientId` ile tekrarlanan bir çıkış, çift barkod okutma sayılır ve yok sayılır.
- Aynı cihaz, farklı alıcı: aynı `DeviceId` üzerinden farklı bir `RecipientId` için yapılan çıkış çelişkili bir atamadır ve ekipmanı `ConflictPending` durumuna geçirir.
- Farklı cihaz: ekipman `CheckedOut` durumundayken başka bir `DeviceId`'den gelen çıkış her zaman çakışır.
- Çözümleme: bir `ConflictResolved` olayı yalnızca `OperatorId` değeri `HandoverReconciler`'a verilen yetkili kimlikler kümesinde ise kabul edilir. Aksi halde `UnauthorizedResolutionException` fırlatılır ve çakışma açık kalır.
- Eşzamanlılık: depo ve `Reconcile` depo örneği üzerinde kilit alır; böylece bir batch diğer iş parçacıklarına göre atomik olarak uygulanır.

## Testleri Çalıştırma

```
dotnet test
```
