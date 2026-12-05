[English](README.md) | Türkçe

# FieldHandover.Core

.NET 10 için çevrimdışı öncelikli (offline-first) ekipman zimmet uzlaştırma kütüphanesi.

## Problem ve Tasarım Gerekçesi

Saha cihazları ağ bağlantısı yokken ekipman teslimlerini (`CheckOut`) ve iadelerini (`Return`) yerel olarak kaydeder, bağlantı sağlandığında senkronize eder. Bu nedenle iki cihaz, birbirinin kaydını görmeden aynı ekipman için teslim kaydı oluşturabilir.

Son Yazan Kazanır (Last-Write-Wins - LWW) yaklaşımında en son zaman damgasına sahip olay mevcut durumun üzerine yazar. Önceki zimmet sahibi sessizce silinir: sistem tek bir kişiyi zimmetli gösterirken iki kişi ekipmanın kendisinde olduğunu düşünür ve hiçbir kayıt bu tutarsızlığı işaretlemez. Cihaz saatleri arasındaki sapmalar (clock skew) hangi yazma işleminin "son" sayılacağını keyfi hale getirir; bu nedenle sonuç tekrarlanabilir değildir.

Bu kütüphane üzerine yazma davranışını engeller:

- Her olay, `EventId` anahtarıyla yalnızca ekleme yapılabilen (append-only) bir günlükte saklanır. Hiçbir kayıt düzenlenmez veya silinmez.
- Mevcut zimmet sahibiyle çelişen ikinci bir teslim kaydı eskisinin yerini almaz. Ekipman `ConflictPending` durumuna geçer ve çelişen olaylar bir `ConflictCase` kaydı altında toplanır.
- Ekipman `ConflictPending` durumundayken gelen yeni teslim ve iade olayları çakışma kaydına eklenir ve durumu değiştirmez.
- Yetkili bir operatör, kazanan teslim kaydını seçerek veya işlemi iptal ederek çakışmayı açıkça çözüme kavuşturur.

Ekipmanın kimde olduğuna zaman damgası sırası değil, yetkili bir kişi karar verir.

İki çevrimdışı cihaz arasındaki veri koruması, yalnızca ekleme yapılabilen (append-only) olay günlüğünden gelir: çelişen her iki teslim kaydı da saklanır, durum `ConflictPending` kilidine alınır ve çözüm kararı ayrı bir `ConflictResolved` olayı olarak eklenir. Süreç içi kilit (bkz. Uzlaştırma & Çakışma Kuralları, Eşzamanlılık) farklı ve daha dar bir mekanizmadır. Yalnızca aynı sunucu belleğine ulaşan paralel senkronizasyon isteklerini sıraya koyar; cihazlar arasındaki çakışmanın çözümünde rolü yoktur.

## Örnek Senaryo İzi

Ekipman `EQ-VHF-014`, birbirinden bağımsız senkronize olan iki saha cihazı.

| # | Kaynak | Olay | Sonuç durum | Günlük |
|---|---|---|---|---|
| 1 | DEV-FIELD-01 | PERS-102'ye CheckOut | `CheckedOut` (PERS-102) | 1. olay saklandı |
| 2 | DEV-FIELD-02 (çevrimdışıydı) | PERS-205'e CheckOut | `ConflictPending` | 1. ve 2. olay `ConflictCase` içinde korundu; üzerine yazılmadı |
| 3 | DEV-FIELD-02 | Return | `ConflictPending` (değişmedi) | aktif çakışmaya eklendi |
| 4 | SUP-01 | ConflictResolved, kazanan = 1. olay | `CheckedOut` (PERS-102) | 1, 2 ve 3. olaylar geçmişte kalır; çözüm 4. olay olarak eklenir |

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
- Eşzamanlılık (yalnızca süreç içi): depo ve `Reconcile` depo örneği üzerinde kilit alır; böylece bir batch aynı süreçteki diğer iş parçacıklarına göre atomik olarak uygulanır. Bu, cihazları birbiriyle uzlaştırmaz; o iş olay günlüğüne aittir (bkz. Problem ve Tasarım Gerekçesi).

## Testleri Çalıştırma

```
dotnet test
```
