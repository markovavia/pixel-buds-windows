# Версия для Microsoft Store

Та же программа, упакованная по правилам магазина. Отличия от файла с GitHub:

- ставится и обновляется сама, без предупреждения о неизвестном издателе: пакет подписывает Microsoft;
- в интернет не выходит совсем: обновления приносит магазин;
- при первом запуске спрашивает, запускаться ли вместе с Windows: без согласия магазин менять это не разрешает ([правила](https://learn.microsoft.com/windows/apps/publish/store-policies), пункт 10.2.8);
- настройки и журнал лежат в папке приложения, Windows удаляет их вместе с ним.

## Первый выпуск

Первые три шага сделаны 25 декабря 2026 года: название BudsNook занято, номер в магазине — 9NTDF5173Q40.

1. **Заведите учётную запись разработчика** на [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com), вариант **Individual**. Это бесплатно. Понадобятся личная учётная запись Microsoft, документ и селфи. Первым делом проверьте, есть ли в списке ваша страна: потом её не сменить. Имя издателя увидят все.
2. **Займите название** в [Partner Center](https://partner.microsoft.com/dashboard): **Apps and games → New product → MSIX or PWA app**. Google просит не ставить свои названия в чужие, поэтому без «Google», «Pixel» и «Pixel Buds». Название держится за вами три месяца.
3. **Впишите значения** из раздела **Product identity** в [identity.psd1](identity.psd1) точь-в-точь, с теми же большими и маленькими буквами, и отправьте правку на GitHub.
4. **Скачайте пакет.** Через несколько минут он появится на GitHub: **Actions → последняя сборка → Artifacts → Microsoft Store**. Внутри архива лежит `PixelBuds.msix`.
5. **Заполните разделы** в Partner Center (**Start submission**):

   | Раздел | Что выбрать |
   |---|---|
   | Pricing and availability | **Base price — Free**. Остальное оставьте как есть |
   | Properties | Адрес политики: `https://github.com/markovavia/pixel-buds-windows/blob/main/PRIVACY.md`. Категория **Utilities + tools**, без подкатегории. На вопрос о личных данных — **Yes** и адрес политики. **Website** — `https://github.com/markovavia/pixel-buds-windows`, **Support contact info** — `https://github.com/markovavia/pixel-buds-windows/issues`. Снимите галочку **Windows can include this product's data in automatic backups to OneDrive**: в политике сказано, что данные остаются на компьютере |
   | Age ratings | Обычная программа, не игра и не соцсеть. Насилия, покупок, рекламы и общения с людьми в ней нет |
   | Packages | `PixelBuds.msix` |
   | Store listings | Тексты и снимки из [listing.md](listing.md), на двух языках |
   | Submission options | Два текста из конца [listing.md](listing.md) |

6. **Нажмите Submit for certification.** Проверка занимает до трёх рабочих дней.
7. **Добавьте ссылку на магазин** в [README.md](../README.md) и [README.en.md](../README.en.md). Обе версии сразу ставить незачем: работать будет та, что запустилась первой.

## Обновление

1. Увеличьте версию в `src/Program.cs` (`AssemblyVersion`). Последнее из четырёх чисел магазин требует оставить нулём.
2. Отправьте правку на GitHub и скачайте новый пакет, как в шаге 4.
3. В Partner Center создайте обновление приложения, замените пакет в **Packages** и напишите, что изменилось, в **What's new in this version**.

## Что здесь лежит

| Файл | Зачем |
|---|---|
| `identity.psd1` | кто издаёт и как называется, из **Product identity** |
| `pack.ps1` | собирает пакет. Нужен Windows SDK, поэтому удобнее на GitHub |
| `AppxManifest.xml`, `Strings` | описание пакета и его подпись на двух языках |
| `listing.md`, `listing` | тексты, снимки и значок для страницы в магазине |

Каждую сборку GitHub проверяет сам: ставит пакет на чистый компьютер, прогоняет самопроверку, открывает окно, убеждается, что автозапуск включается только после согласия, и запускает Windows App Certification Kit, набор проверок самой Microsoft ([check.ps1](../.github/check.ps1)). Человек в магазине посмотрит приложение ещё раз.
