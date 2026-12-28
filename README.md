# راه‌اندازی روی VS Code (macOS M1 Pro)

## ۱) نصب پیش‌نیازها
```bash
# دات‌نت SDK نسخه arm64 (نه x64!)
brew install --cask dotnet-sdk

# قالب‌های Avalonia (فقط بار اول)
dotnet new install Avalonia.Templates
```

## ۲) اکستنشن‌های VS Code
- `C# Dev Kit` (Microsoft)
- `Avalonia for VSCode` (پیش‌نمایش زنده XAML)

## ۳) اجرا
```bash
cd VoiceDiary
dotnet restore
dotnet run
```

اولین اجرا کند است (دانلود پکیج‌ها)، اجراهای بعدی سریع می‌شوند.

## نکته M1 Pro
اگر دات‌نت را با Homebrew نصب کنی به‌صورت بومی arm64 اجرا می‌شود
(نه زیر Rosetta) — این برای پرفورمنس بعدی (فراخوانی whisper.cpp/Ollama) مهم است.
با دستور زیر مطمئن شو:
```bash
dotnet --info | grep RID
# باید osx-arm64 نشان دهد
```

## روش‌های ضبط

- **نگه دارید برای ضبط:** با فشردن دکمه ضبط شروع می‌شود و با رهاکردن آن، ضبط پایان می‌یابد و تبدیل به متن آغاز می‌شود.
- **شروع ضبط / مکث ضبط / ادامه ضبط:** با کلیک اول ضبط شروع می‌شود؛ کلیک‌های بعدی بین مکث و ادامه جابه‌جا می‌شوند. زمان مکث در فایل صوتی نهایی ذخیره نمی‌شود.
- **پایان ضبط:** در حالت کلیکی، چه هنگام ضبط و چه هنگام مکث، بخش‌های ضبط‌شده را در یک خاطره ذخیره می‌کند و تبدیل به متن را آغاز می‌کند.

پس از ذخیرهٔ صدا و ورود آن به صف، می‌توانید ضبط بعدی را شروع کنید. تبدیل به متن در پس‌زمینه انجام می‌شود.

## کیفیت ضبط و تبدیل گفتار به متن

در **تنظیمات ← ضبط صدا** می‌توانید کیفیت، زبان گفتار و فیلترهای صدا را انتخاب کنید. ضبط پیش‌فرض WAV تک‌کاناله، ۴۸ کیلوهرتز و ۲۴ بیت است و هر دقیقه حدود ۸٫۶۴ مگابایت فضا می‌گیرد. گزینه‌های ۳۲ و ۱۶ کیلوهرتز از عمق ۱۶ بیت استفاده می‌کنند. تنظیم کیفیت و فیلتر برای کل جلسه، از جمله پس از مکث، ثابت می‌ماند.

- کاهش نویز و تنظیم بلندی صدا اختیاری و پیش‌فرض خاموش است. این فیلترها هنگام ضبط روی فایل ذخیره‌شده اعمال می‌شوند.
- فایل اصلی مستقیماً به `whisper-cli` داده می‌شود. در حالت خودکار، Whisper ابتدا زبان گفتار را تشخیص می‌دهد. برای فارسی و انگلیسی متن راهنمای همان زبان تنظیم می‌شود. برای زبان‌های دیگر راهنمای فارسی یا انگلیسی تحمیل نمی‌شود.
- تشخیص گفتار با Silero هنگام تبدیل به متن انجام می‌شود و سکوت را از فایل ضبط‌شده پاک نمی‌کند. اگر مدل نصب نیست، دکمهٔ نصب آن در بخش ضبط صدا نمایش داده می‌شود. مدل تبدیل به متن را می‌توانید در صفحهٔ مدل‌ها انتخاب کنید.
- متن خام با پسوند `.wav.txt` و نسخهٔ ویرایش‌شده با پسوند `.md` نگهداری می‌شوند.

## Recording and transcription

Under **Settings → Recording**, choose 48 kHz / 24-bit mono WAV (default, 8.64 MB per minute) or 32/16 kHz at 16 bits. Optional noise reduction and volume balancing affect the saved recording and are off by default. These settings stay fixed through pause and resume.

VoiceDiary passes the original WAV directly to `whisper-cli`. The initial prompt follows the selected speech language, independent of the interface. Auto-detect runs a language check first and supplies a prompt only for Persian or English. Silero skips silence during transcription without cutting the original audio. Install it in Recording settings if absent. Switch between Large-v3 and Turbo on the Models page. The raw `.wav.txt` transcript is kept separately from the edited `.md` note.

## پشتیبان‌گیری و بازیابی

در **تنظیمات ← پشتیبان‌گیری و بازیابی** مقصد را انتخاب کنید. مسیر پیش‌فرض پوشهٔ `VoiceDiary/Backups` در اسناد کاربر است. برای محافظت در برابر خرابی دستگاه، پوشه‌ای خصوصی روی یک دیسک دیگر انتخاب کنید. فایل ZIP رمزگذاری نشده و شامل خاطرات سطل زباله هم هست.

- «پشتیبان‌گیری اکنون» یک نسخهٔ کامل می‌سازد. پشتیبان‌گیری روزانه در ابتدا خاموش است. پس از فعال‌سازی، برنامه در شروع و هر ۱۵ دقیقه زمان آخرین نسخهٔ موفق را بررسی می‌کند. نسخهٔ دستی موفق هم برای همان روز حساب می‌شود. هنگام بسته بودن برنامه کاری انجام نمی‌شود. نسخه‌های قدیمی را خودتان مدیریت کنید.
- برای بازیابی، فایل ZIP را انتخاب کنید، مقصد را بررسی کنید و «بازیابی خاطرات» را بزنید. فقط خاطرات با شناسهٔ جدید به پوشهٔ ضبط فعلی اضافه می‌شوند. خاطرات با تاریخ و ساعت یکسان و مواردی که فایل هم‌نام دارند رد می‌شوند. برای برگرداندن خاطره‌ای که هنوز در سطل زباله است، از خود سطل زباله استفاده کنید.
- نسخه شامل صداهای ثبت‌شده در آرشیو، متن خام، Markdown، اطلاعات کارت خاطره، علاقه‌مندی‌ها، وضعیت سطل زباله و نشانگر صف پردازش است. قطعات ضبط ناتمام، مدل‌ها، تنظیمات و نمایهٔ جست‌وجو در نسخه نیستند. نمایه هنگام ورود به جست‌وجو همگام می‌شود.

## Backup and restore

In **Settings → Backup and restore**, choose a private destination, preferably on another drive. The default is `VoiceDiary/Backups` under Documents. ZIP archives are unencrypted and include trash. Keep only the copies you need.

Daily backup is opt-in. VoiceDiary checks on activation, at startup and every 15 minutes while open. A successful manual backup counts for that day. Each ZIP contains archived audio, raw text, Markdown, card metadata, favorites, trash status and pending processing markers. Unfinished recording segments, models, preferences and the rebuildable search index are excluded.

Choose a trusted VoiceDiary ZIP, review the destination and select **Restore memories**. Only missing memories are added to the current recordings folder. Matching timestamps or filenames are skipped. To recover an entry still in the trash, restore it from the trash instead.
