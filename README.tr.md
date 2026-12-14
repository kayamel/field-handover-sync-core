[English](README.md) | TÃ¼rkÃ§e

# FieldHandover.Core

.NET 10 iÃ§in Ã§evrimdÄ±ÅŸÄ± Ã¶ncelikli (offline-first) ekipman zimmet uzlaÅŸtÄ±rma kÃ¼tÃ¼phanesi.

## Problem ve TasarÄ±m GerekÃ§esi

Saha cihazlarÄ± aÄŸ baÄŸlantÄ±sÄ± yokken ekipman teslimlerini (`CheckOut`) ve iadelerini (`Return`) yerel olarak kaydeder, baÄŸlantÄ± saÄŸlandÄ±ÄŸÄ±nda senkronize eder. Bu nedenle iki cihaz, birbirinin kaydÄ±nÄ± gÃ¶rmeden aynÄ± ekipman iÃ§in teslim kaydÄ± oluÅŸturabilir.

Son Yazan KazanÄ±r (Last-Write-Wins - LWW) yaklaÅŸÄ±mÄ±nda en son zaman damgasÄ±na sahip olay mevcut durumun Ã¼zerine yazar. Ã–nceki zimmet sahibi sessizce silinir: sistem tek bir kiÅŸiyi zimmetli gÃ¶sterirken iki kiÅŸi ekipmanÄ±n kendisinde olduÄŸunu dÃ¼ÅŸÃ¼nÃ¼r ve hiÃ§bir kayÄ±t bu tutarsÄ±zlÄ±ÄŸÄ± iÅŸaretlemez. Cihaz saatleri arasÄ±ndaki sapmalar (clock skew) hangi yazma iÅŸleminin "son" sayÄ±lacaÄŸÄ±nÄ± keyfi hale getirir; bu nedenle sonuÃ§ tekrarlanabilir deÄŸildir.

Bu kÃ¼tÃ¼phane Ã¼zerine yazma davranÄ±ÅŸÄ±nÄ± engeller:

- Her olay, `EventId` anahtarÄ±yla yalnÄ±zca ekleme yapÄ±labilen (append-only) bir gÃ¼nlÃ¼kte saklanÄ±r. HiÃ§bir kayÄ±t dÃ¼zenlenmez veya silinmez.
- Mevcut zimmet sahibiyle Ã§eliÅŸen ikinci bir teslim kaydÄ± eskisinin yerini almaz. Ekipman `ConflictPending` durumuna geÃ§er ve Ã§eliÅŸen olaylar bir `ConflictCase` kaydÄ± altÄ±nda toplanÄ±r.
- Ekipman `ConflictPending` durumundayken gelen yeni teslim ve iade olaylarÄ± Ã§akÄ±ÅŸma kaydÄ±na eklenir ve durumu deÄŸiÅŸtirmez.
- Yetkili bir operatÃ¶r, kazanan teslim kaydÄ±nÄ± seÃ§erek veya iÅŸlemi iptal ederek Ã§akÄ±ÅŸmayÄ± aÃ§Ä±kÃ§a Ã§Ã¶zÃ¼me kavuÅŸturur.

EkipmanÄ±n kimde olduÄŸuna zaman damgasÄ± sÄ±rasÄ± deÄŸil, yetkili bir kiÅŸi karar verir.

Ä°ki Ã§evrimdÄ±ÅŸÄ± cihaz arasÄ±ndaki veri korumasÄ±, yalnÄ±zca ekleme yapÄ±labilen (append-only) olay gÃ¼nlÃ¼ÄŸÃ¼nden gelir: Ã§eliÅŸen her iki teslim kaydÄ± da saklanÄ±r, durum `ConflictPending` kilidine alÄ±nÄ±r ve Ã§Ã¶zÃ¼m kararÄ± ayrÄ± bir `ConflictResolved` olayÄ± olarak eklenir. SÃ¼reÃ§ iÃ§i kilit (bkz. UzlaÅŸtÄ±rma & Ã‡akÄ±ÅŸma KurallarÄ±, EÅŸzamanlÄ±lÄ±k) farklÄ± ve daha dar bir mekanizmadÄ±r. YalnÄ±zca aynÄ± sunucu belleÄŸine ulaÅŸan paralel senkronizasyon isteklerini sÄ±raya koyar; cihazlar arasÄ±ndaki Ã§akÄ±ÅŸmanÄ±n Ã§Ã¶zÃ¼mÃ¼nde rolÃ¼ yoktur.

## Ã–rnek Senaryo Ä°zi

Ekipman `EQ-VHF-014`, birbirinden baÄŸÄ±msÄ±z senkronize olan iki saha cihazÄ±.

| # | Kaynak | Olay | SonuÃ§ durum | GÃ¼nlÃ¼k |
|---|---|---|---|---|
| 1 | DEV-FIELD-01 | PERS-102'ye CheckOut | `CheckedOut` (PERS-102) | 1. olay saklandÄ± |
| 2 | DEV-FIELD-02 (Ã§evrimdÄ±ÅŸÄ±ydÄ±) | PERS-205'e CheckOut | `ConflictPending` | 1. ve 2. olay `ConflictCase` iÃ§inde korundu; Ã¼zerine yazÄ±lmadÄ± |
| 3 | DEV-FIELD-02 | Return | `ConflictPending` (deÄŸiÅŸmedi) | aktif Ã§akÄ±ÅŸmaya eklendi |
| 4 | SUP-01 | ConflictResolved, kazanan = 1. olay | `CheckedOut` (PERS-102) | 1, 2 ve 3. olaylar geÃ§miÅŸte kalÄ±r; Ã§Ã¶zÃ¼m 4. olay olarak eklenir |

## Durum Makinesi

Durumlar: `Available`, `CheckedOut`, `ConflictPending`, `Maintenance`. Yeni bir ekipman kaydÄ± `Available` olarak baÅŸlar.

| Mevcut durum | Olay | SonuÃ§ |
|---|---|---|
| Available | CheckOut | CheckedOut (zimmetli = RecipientId) |
| Available | SendToMaintenance | Maintenance |
| Available | Return, ConflictResolved | Yok sayÄ±lÄ±r |
| Available | ReturnFromMaintenance | `HandoverDomainException` |
| CheckedOut | Return | Available |
| CheckedOut | CheckOut, aynÄ± cihaz ve aynÄ± RecipientId | Yok sayÄ±lÄ±r |
| CheckedOut | CheckOut, farklÄ± cihaz veya farklÄ± RecipientId | ConflictPending |
| CheckedOut | SendToMaintenance | `HandoverDomainException` |
| CheckedOut | ReturnFromMaintenance | `HandoverDomainException` |
| ConflictPending | CheckOut, Return | Ã‡akÄ±ÅŸma listesine eklenir, durum deÄŸiÅŸmez |
| ConflictPending | WinningEventId iÃ§eren ConflictResolved | CheckedOut (zimmetli = kazanan olayÄ±n RecipientId'si) |
| ConflictPending | WinningEventId iÃ§ermeyen ConflictResolved | Available |
| ConflictPending | SendToMaintenance, ReturnFromMaintenance | `HandoverDomainException` |
| Maintenance | ReturnFromMaintenance | Available |
| Maintenance | CheckOut, Return | `HandoverDomainException` |
| Maintenance | SendToMaintenance | Yok sayÄ±lÄ±r |

Listelenmeyen her kombinasyon durumu deÄŸiÅŸtirmeden yok sayÄ±lÄ±r. `WinningEventId` deÄŸeri aktif vakadaki bir `CheckOut` olayÄ±na karÅŸÄ±lÄ±k gelmeyen bir `ConflictResolved` olayÄ± yok sayÄ±lÄ±r ve Ã§akÄ±ÅŸma aÃ§Ä±k kalÄ±r.

## UzlaÅŸtÄ±rma & Ã‡akÄ±ÅŸma KurallarÄ±

- Ä°dempotentlik: `EventId` deÄŸeri depoda zaten bulunan bir olay atlanÄ±r. Bir toplu gÃ¶nderimi (batch) yeniden gÃ¶ndermenin etkisi yoktur.
- SÄ±ralama: her batch, uygulanmadan Ã¶nce `OccurredAtUtc` deÄŸerine gÃ¶re, eÅŸitlikte `EventId` (ordinal) ile sÄ±ralanÄ±r.
- Reddedilen olaylar: istisna fÄ±rlatan bir olay depolanmaz; bÃ¶ylece dÃ¼zeltilip yeniden gÃ¶nderilebilir. AynÄ± batch iÃ§inde istisnadan Ã¶nce uygulanan olaylar uygulanmÄ±ÅŸ kalÄ±r; sonrakiler iÅŸlenmez.
- AynÄ± cihaz, aynÄ± alÄ±cÄ±: aynÄ± `DeviceId` ve aynÄ± `RecipientId` ile tekrarlanan bir Ã§Ä±kÄ±ÅŸ, Ã§ift barkod okutma sayÄ±lÄ±r ve yok sayÄ±lÄ±r.
- AynÄ± cihaz, farklÄ± alÄ±cÄ±: aynÄ± `DeviceId` Ã¼zerinden farklÄ± bir `RecipientId` iÃ§in yapÄ±lan Ã§Ä±kÄ±ÅŸ Ã§eliÅŸkili bir atamadÄ±r ve ekipmanÄ± `ConflictPending` durumuna geÃ§irir.
- FarklÄ± cihaz: ekipman `CheckedOut` durumundayken baÅŸka bir `DeviceId`'den gelen Ã§Ä±kÄ±ÅŸ her zaman Ã§akÄ±ÅŸÄ±r.
- Ã‡Ã¶zÃ¼mleme: bir `ConflictResolved` olayÄ± yalnÄ±zca `OperatorId` deÄŸeri `HandoverReconciler`'a verilen yetkili kimlikler kÃ¼mesinde ise kabul edilir. Aksi halde `UnauthorizedResolutionException` fÄ±rlatÄ±lÄ±r ve Ã§akÄ±ÅŸma aÃ§Ä±k kalÄ±r.
- EÅŸzamanlÄ±lÄ±k (yalnÄ±zca sÃ¼reÃ§ iÃ§i): depo ve `Reconcile` depo Ã¶rneÄŸi Ã¼zerinde kilit alÄ±r; bÃ¶ylece bir batch aynÄ± sÃ¼reÃ§teki diÄŸer iÅŸ parÃ§acÄ±klarÄ±na gÃ¶re atomik olarak uygulanÄ±r. Bu, cihazlarÄ± birbiriyle uzlaÅŸtÄ±rmaz; o iÅŸ olay gÃ¼nlÃ¼ÄŸÃ¼ne aittir (bkz. Problem ve TasarÄ±m GerekÃ§esi).

## Testleri Ã‡alÄ±ÅŸtÄ±rma

```
dotnet test
```
