# دليل تشغيل الـ Host Portal على Windows خطوة بخطوة

الدليل ده بيشرحلك إزاي تنزّل الكود، تشغّله بطريقتين، وتشوف كل جزء في البورتال شغال بعينك.
كل الأوامر وأسماء الملفات مكتوبة بالإنجليزي زي ما هي بالظبط، انسخها زي ما هي.

> الدليل متحدّث على الكود اللي على `main` يوم 20 ديسمبر 2026، بعد PR 1 لحد PR 10:
> الـ frontend بقى Vue 3، وفيه قفل بعد الباسوردات الغلط، وتغيير الأدوار بيوصل من غير ما الشخص يسجل دخول تاني.
> كل خطوة مكتوب جنبها **"المفروض تشوف"**، عشان تعرف إنك ماشي صح.

---

## الفهرس

0. [فكرة سريعة: إيه اللي هتشغّله](#0)
1. [البرامج اللي لازم تنزّلها](#1)
2. [تنزيل الكود](#2)
3. [الطريقة الأولى: التشغيل للتطوير بـ Aspire (الأسهل)](#3)
4. [الطريقة التانية: التشغيل زي الـ production بـ Docker Compose](#4)
5. [جولة على كل ميزة: تدوس على إيه وتشوف إيه](#5)
6. [الـ frontend بقى Vue: لو عندك نسخة قديمة، وتقرا الكود منين](#6)
7. [تشغيل الاختبارات](#7)
8. [مشاكل شائعة وحلها](#8)
9. [إيه اللي اتجرّب وإيه اللي ماتجربش](#9)

---

<a id="0"></a>
## 0. فكرة سريعة: إيه اللي هتشغّله

البورتال عبارة عن 6 تطبيقات .NET + واجهة (frontend):

| التطبيق | بيعمل إيه | العنوان في وضع التطوير |
|---|---|---|
| `identity` | سيرفر تسجيل الدخول (OpenIddict) | https://localhost:7001 |
| `host` | البورتال نفسه: الـ shell + الـ gateway + الإشعارات + الـ audit | https://localhost:7000 |
| `system-a` | سيستم حديث بيقبل JWT | https://localhost:7101 |
| `system-b` | سيستم قديم (legacy) ليه login خاص بيه، بيفتح في iframe | https://localhost:7102 |
| `system-c` | سيستم بيقبل API key بس | https://localhost:7103 |
| `leave-requests` | سيستم طلبات الإجازة (micro-frontend جوه الـ shell) | https://localhost:7104 |

وفيه طريقتين للتشغيل:

| | الطريقة الأولى: Aspire | الطريقة التانية: Docker Compose |
|---|---|---|
| الهدف | التطوير اليومي | تشوف الشكل الحقيقي زي الـ production |
| قاعدة البيانات | SQLite (ملفات جنب كل مشروع) | PostgreSQL |
| تسجيل الدخول | مستخدمين تجريبيين `alice` و `bob` و `carol` | دول + مستخدمين الـ directory (`dave`, `erin`, `frank`) + Partner sign-in |
| شاشة المراقبة | Aspire dashboard (logs و traces و metrics) | `docker compose logs` |
| عنوان البورتال | https://localhost:7000 | https://portal.localhost:7000 |

> ماتشغّلش الطريقتين مع بعض: الاتنين بيستخدموا نفس الـ ports (7000 و 7001). وقّف واحدة قبل ما تشغّل التانية.

---

<a id="1"></a>
## 1. البرامج اللي لازم تنزّلها

نزّل البرامج دي مرة واحدة بس:

| البرنامج | النسخة | ليه | منين |
|---|---|---|---|
| Git for Windows | أي نسخة حديثة | تنزيل الكود + **Git Bash** اللي هتحتاجه في خطوة الـ `.env` | https://git-scm.com/download/win |
| .NET SDK | **10.0.100 أو أحدث من 10** (الملف `global.json` بيطلب `10.0.100` ومسموح أي feature أحدث) | بناء وتشغيل الـ backend | https://dotnet.microsoft.com/download/dotnet/10.0 |
| Node.js | **22 أو أحدث** (الملف `src/Frontend/package.json` فيه `"node": ">=22"`، والـ CI بيستخدم 22) | بناء الـ frontend | https://nodejs.org (اختار نسخة LTS 22 أو أحدث) |
| Docker Desktop | أي نسخة حديثة، مع **WSL 2** | Aspire بيحتاجه عشان Redis، والطريقة التانية كلها عليه | https://www.docker.com/products/docker-desktop |
| محرر (اختياري) | VS Code أو Visual Studio | قراءة الكود | |

### اتأكد إن كله اتنزّل صح

افتح **PowerShell** (أو Windows Terminal) واكتب:

```powershell
git --version
dotnet --list-sdks
node --version
npm --version
docker version
docker compose version
```

**المفروض تشوف:**
- `dotnet --list-sdks` فيه سطر بيبدأ بـ `10.0.` (مثلاً `10.0.116`).
- `node --version` بيبدأ بـ `v22` أو أكبر.
- `docker version` فيه جزء اسمه `Server:`. لو ظهر error فيه `cannot connect` يبقى Docker Desktop مش شغال: افتحه واستنى لحد ما يقول **Engine running**.

### شهادة HTTPS للتطوير (مرة واحدة بس)

```powershell
dotnet dev-certs https --trust
```

**المفروض تشوف:** نافذة من Windows بتسألك لو عايز تثق في الشهادة دي (localhost). دوس **Yes**.
ده بيخلّي المتصفح يفتح `https://localhost:...` من غير تحذير، وبيخلّي التطبيقات تكلّم بعض على HTTPS.

---

<a id="2"></a>
## 2. تنزيل الكود

### خطوة 2.1: clone مع إعداد مهم لنهايات السطور

افتح PowerShell في مكان قصير (مثلاً `C:\src`) واكتب:

```powershell
mkdir C:\src -Force
cd C:\src
git clone -c core.autocrlf=false https://github.com/ahmednasser203/host-portal.git
cd host-portal
```

> **ليه `-c core.autocrlf=false`؟** Git على Windows ساعات بيحوّل نهايات السطور لـ Windows style (CRLF).
> لو ده حصل، السكربت `deploy/new-env.sh` بيقع بالـ error ده: `set: -: invalid option` (جرّبتها وطلعت كده فعلاً).
> الإعداد ده بيسيب الملفات زي ما هي في الـ repo.

لو الـ repo خاص (private)، Git هيفتحلك نافذة تسجيل دخول GitHub. سجّل دخول بحسابك.

**المفروض تشوف:** فولدر `C:\src\host-portal` فيه `README.md` و `compose.yaml` و `src` و `deploy` و `tests`.

### خطوة 2.2: اتأكد إنك على main وعلى آخر نسخة

```powershell
git switch main
git pull
git log --oneline -3
```

**المفروض تشوف:** أول سطر فيه `Merge pull request #10` أو حاجة أحدث منه.

> لو كان عندك الكود من قبل كده وبنيت الـ frontend، اعمل `npm ci` تاني قبل `npm run build` (الـ packages اتغيرت من React لـ Vue). شوف [الجزء 6](#6).

---

<a id="3"></a>
## 3. الطريقة الأولى: التشغيل للتطوير بـ Aspire

Aspire بيشغّل الـ 6 تطبيقات + Redis مرة واحدة، ويفتحلك dashboard تشوف فيه الـ logs والـ traces.

### خطوة 3.1: ابني الـ frontend

الـ frontend مش متخزّن جاهز في الـ repo، لازم تبنيه الأول:

```powershell
cd C:\src\host-portal\src\Frontend
npm ci
npm run build
cd ..\..
```

**المفروض تشوف:**
- `npm ci` يخلص بسطر زي `added ... packages`.
- `npm run build` يطبع شوية ملفات ويخلص بـ `✓ built in ...` تلات مرات (الـ SDK، الـ shell، وموديول الإجازات).
- اتعمل فولدر `src\Host\HostPortal.Host\wwwroot` وفولدر `src\Systems\LeaveRequests.Api\wwwroot`.

> لو نسيت الخطوة دي، البورتال هيفتح صفحة بتقول إن الـ shell لسه ماتبناش.

### خطوة 3.2: اتأكد إن Docker Desktop شغال

Aspire بيشغّل Redis في container، فلازم Docker Desktop يكون مفتوح ومكتوب فيه **Engine running**.

### خطوة 3.3: شغّل Aspire

من فولدر الـ repo (`C:\src\host-portal`):

```powershell
dotnet run --project src/AppHost/HostPortal.AppHost
```

أول مرة بياخد وقت: بيبني المشاريع، وبينزّل أداة Aspire (Aspire CLI 17.0.2)، وبينزّل صورة Redis.

**المفروض تشوف** في الآخر سطور زي دي:

```
Login to the dashboard at https://localhost:17000/login?t=xxxxxxxxxxxx
Distributed application started. Press Ctrl+C to shut down.
```

> خلّي الـ terminal ده مفتوح. لما تحب توقّف كله، ارجعله ودوس **Ctrl+C**.
> Aspire ممكن يعمل ملف اسمه `src/AppHost/HostPortal.AppHost/aspire.config.json`. ده طبيعي، سيبه أو امسحه، مش مهم.

### خطوة 3.4: افتح الـ Aspire dashboard

دوس على اللينك اللي فيه `login?t=` (لازم اللينك ده بالظبط، عشان فيه الـ token بتاع الدخول).

**المفروض تشوف:** صفحة **Resources** فيها 7 حاجات: `redis`, `identity`, `host`, `system-a`, `system-b`, `system-c`, `leave-requests`، وكلهم حالتهم **Running**.

اللي تقدر تتفرج عليه في الـ dashboard:

| الصفحة | تشوف فيها إيه |
|---|---|
| **Resources** | كل تطبيق وحالته واللينكات بتاعته. دوس على لينك `host` اللي فيه `https://localhost:7000` عشان تفتح البورتال |
| **Console** | الـ logs زي ما بتطلع في الـ terminal، تقدر تختار تطبيق واحد |
| **Structured** | الـ logs متقسمة، وكل سطر عليه اسم السيستم والـ correlation id والـ user id |
| **Traces** | كل request ورحلته بين التطبيقات. مثلاً لما تفتح Leave requests هتشوف request رايح لـ `host` وبعدين `identity` (token exchange) وبعدين `leave-requests` |
| **Metrics** | أرقام زي عدد الـ requests والوقت |

> **جرّب:** افتح Leave requests في البورتال، وارجع للـ dashboard، افتح **Traces** ودوس على أحدث trace. هتشوف الرحلة كاملة.

### خطوة 3.5: افتح البورتال

افتح https://localhost:7000

**المفروض تشوف:** صفحة تسجيل دخول من سيرفر الـ identity (العنوان بيبقى `localhost:7001`).

### المستخدمين في وضع التطوير

الباسورد لكلهم: `Passw0rd!`

| المستخدم | الأدوار (roles) | هيشوف إيه |
|---|---|---|
| `alice` | `portal-admin` + كل أدوار السيستمات + `leave-requests-approver` | كل السيستمات، صفحة **Administration**، وتبويب **To approve** في الإجازات |
| `bob` | `system-a-user`, `system-b-user`, `leave-requests-user` | System A و System B و Leave requests (يقدر يطلب إجازة، مايقدرش يوافق) |
| `carol` | `system-c-user` | System C بس |

وكمان System B ليه login خاص بيه لو فتحته مباشرة على https://localhost:7102 :
`alice.b` أو `bob.b` والباسورد `Legacy1!`.

> المستخدمين دول متعرّفين في `src/Identity/HostPortal.Identity/appsettings.Development.json`.

اقفز لـ [الجزء 5](#5) عشان تعمل الجولة على كل ميزة.

### بديل: من غير Aspire (لو Docker مش متاح)

تقدر تشغّل كل تطبيق في terminal لوحده (هيبقوا 6 terminals، والكاش هيبقى في الذاكرة بس من غير Redis):

```powershell
dotnet run --project src/Identity/HostPortal.Identity      # https://localhost:7001
dotnet run --project src/Host/HostPortal.Host              # https://localhost:7000
dotnet run --project src/Systems/SystemA.Api               # https://localhost:7101
dotnet run --project src/Systems/SystemB.Legacy            # https://localhost:7102
dotnet run --project src/Systems/SystemC.Api               # https://localhost:7103
dotnet run --project src/Systems/LeaveRequests.Api         # https://localhost:7104
```

بعدها افتح https://localhost:7000. مفيش dashboard في الطريقة دي.

### لو عايز تعدّل في الـ frontend وتشوف التعديل على طول

في terminal تاني:

```powershell
cd C:\src\host-portal\src\Frontend
npm run watch
```

ده بيعيد بناء الـ shell وموديول الإجازات كل ما تحفظ ملف. اعمل refresh في المتصفح.

---

<a id="4"></a>
## 4. الطريقة التانية: التشغيل زي الـ production بـ Docker Compose

هنا كل تطبيق في container لوحده، HTTPS بين كله، PostgreSQL، Redis، و directory تجريبي (OpenLDAP) بدل Active Directory، و identity provider تجريبي للشركاء.
مش محتاج .NET ولا Node هنا، Docker بس (الـ build بيحصل جوه الـ containers).

> لو Aspire شغال، وقّفه الأول بـ **Ctrl+C**.

### خطوة 4.1: اعمل ملف الأسرار `.env` (مرة واحدة)

الملف `compose.yaml` بيقرا كل الباسوردات والأسرار من ملف `.env`، والسكربت `deploy/new-env.sh` بيعمله بقيم عشوائية.
السكربت ده `sh`، فشغّله من **Git Bash** (بيجي مع Git for Windows، وفيه `openssl` و `sha256sum` اللي السكربت محتاجهم):

1. افتح فولدر `C:\src\host-portal` في File Explorer.
2. كليك يمين ← **Open Git Bash here** (على Windows 11 ممكن تلاقيها تحت **Show more options**).
3. اكتب:

```bash
bash deploy/new-env.sh
```

**المفروض تشوف:** `Wrote .env`، واتعمل ملف `.env` في فولدر الـ repo.

الملف فيه 13 قيمة، كلها عشوائية ومحدش محتاج يحفظها:

| المتغير | بيستخدمه مين |
|---|---|
| `CERT_PASSWORD` | باسورد ملفات الشهادات اللي بتتعمل أول تشغيل |
| `POSTGRES_PASSWORD` | باسورد PostgreSQL |
| `HOST_PORTAL_CLIENT_SECRET` | السر بين البورتال وسيرفر الـ identity |
| `IDENTITY_SERVICE_SECRET`, `SYSTEM_A_SERVICE_SECRET`, `SYSTEM_B_SERVICE_SECRET`, `SYSTEM_C_SERVICE_SECRET`, `LEAVE_REQUESTS_SERVICE_SECRET` | كل سيستم بيستخدم سره عشان يبعت audit events وإشعارات للبورتال |
| `SYSTEM_B_SHARED_SECRET` | المفتاح اللي الـ gateway بيوقّع بيه الـ headers لـ System B |
| `SYSTEM_C_API_KEY` و `SYSTEM_C_API_KEY_SHA256` | الـ API key بتاع System C، والـ hash بتاعه اللي System C بيقارن بيه |
| `LDAP_ADMIN_PASSWORD` | باسورد الأدمن في الـ directory التجريبي (OpenLDAP). سيرفر الـ identity بيستخدمه عشان يدوّر على المستخدمين (`Ldap__BindPassword`) |
| `PARTNER_IDP_CLIENT_SECRET` | السر بين سيرفر الـ identity والـ provider التجريبي للشركاء (`partner-idp`) |

> - **ماترفعش `.env` على GitHub أبداً.** هو أصلاً في `.gitignore`.
> - السكربت مش هيكتب فوق `.env` موجود. لو عايز أسرار جديدة شوف [مشكلة 8.6](#86).

### خطوة 4.2: ابني وشغّل

ارجع لـ PowerShell في `C:\src\host-portal`:

```powershell
docker compose up --build -d
```

أول مرة بتاخد وقت (بينزّل صور .NET و Node و PostgreSQL و Redis و OpenLDAP، وبيبني 8 images).

**المفروض تشوف** في الآخر سطور `Started` لكل container. بعد كده اكتب:

```powershell
docker compose ps
```

**المفروض تشوف:** `host`, `identity`, `system-a`, `system-b`, `system-c`, `leave-requests`, `ldap`, `partner-idp`, `redis` حالتهم `Up`، و `postgres` حالته `Up (healthy)`.
الـ `certs` مش هيظهر هنا لأنه بيشتغل مرة ويخلص (تشوفه بـ `docker compose ps -a` وحالته `Exited (0)`، وده طبيعي).

> استنى دقيقة بعد التشغيل، التطبيقات بتعمل migrations لقاعدة البيانات أول ما تقوم.

### خطوة 4.3: خلّي المتصفح يثق في شهادة البورتال

أول تشغيل بيعمل CA خاص بيه (شهادة جذر) وشهادة للسيرفرات. من غير الخطوة دي المتصفح هيقولك "Your connection is not private".

1. انسخ الشهادة من الـ container:

```powershell
docker compose cp host:/certs/ca.crt ./portal-ca.crt
```

2. ضيفها في الشهادات الموثوقة بتاعة المستخدم بتاعك على Windows:

```powershell
certutil -user -addstore Root portal-ca.crt
```

Windows هيفتحلك تحذير أمني بيسألك لو متأكد. دوس **Yes**.
(أو: دبل كليك على `portal-ca.crt` ← **Install Certificate** ← **Current User** ← **Place all certificates in the following store** ← **Trusted Root Certification Authorities**.)

3. اقفل المتصفح خالص وافتحه تاني.

> - Chrome و Edge بيستخدموا شهادات Windows. Firefox ليه قايمة لوحده، فلو بتستخدمه ضيف الشهادة من إعداداته (Certificates ← Import).
> - الشهادة دي للتجربة على جهازك بس. لو مسحت الـ volumes (`down -v`) هيتعمل CA جديد ولازم تعيد الخطوة دي.
> - لو مش عايز تثق فيها، تقدر تدوس **Advanced ← Proceed** في المتصفح وخلاص، بس هتعملها لكل عنوان (portal و identity و idp).

### خطوة 4.4: افتح البورتال

| العنوان | إيه هو |
|---|---|
| https://portal.localhost:7000 | البورتال |
| https://identity.localhost:7001 | سيرفر تسجيل الدخول |
| https://idp.localhost:7300 | الـ provider التجريبي للشركاء |

> Chrome و Edge و Firefox بيعرفوا لوحدهم إن أي حاجة `.localhost` معناها جهازك، فمش محتاج تعدّل ملف `hosts`.

**المفروض تشوف:** صفحة تسجيل دخول فيها جزء **Company account** وزرار **Sign in with Partner sign-in**.

### المستخدمين في وضع الـ containers

الباسورد لكلهم: `Passw0rd!`

**حسابات الشركة (من الـ directory التجريبي، الملف `deploy/ldap/directory.ldif`):**

| المستخدم | الجروبات | الأدوار اللي بتطلع منها | هيشوف إيه |
|---|---|---|---|
| `dave` (Dave Director) | Portal Admins + Staff | `portal-admin`, `system-a-user`, `system-b-user`, `leave-requests-user` | Leave requests و System A و System B + **Administration** |
| `erin` (Erin Engineer) | Staff + Approvers | `system-a-user`, `system-b-user`, `leave-requests-user`, `leave-requests-approver` | نفس السيستمات + تبويب **To approve** |
| `frank` (Frank Field) | Staff | `system-a-user`, `system-b-user`, `leave-requests-user` | نفس السيستمات، يقدر يطلب إجازة بس |

(تحويل الجروبات لأدوار متعرّف في `deploy/settings/identity.json` تحت `GroupRoles`.)

> System B هيظهر في قايمتهم، بس لما يفتحوه هيقولهم إن حسابهم مش مربوط بحساب في System B، لأنه عنده حسابات لـ `alice` و `bob` بس. استخدم `alice` عشان تجرّب System B.

**Partner sign-in (الـ provider التجريبي):**

| الشخص | الدور عنده | يبقى في البورتال |
|---|---|---|
| Pat Partner | `partner` | `system-a-user`، يعني هيشوف System A |
| Sam Supplier | `supplier` | مفيش دور متوصّل بيه، فهيدخل ومش هيشوف أي سيستم |

**والمستخدمين التجريبيين القدام** (`alice`, `bob`, `carol`) شغالين برضه هنا بنفس الأدوار.

### أوامر مفيدة للـ containers

```powershell
docker compose ps                    # حالة كل container
docker compose logs -f host          # logs بتاعة البورتال (Ctrl+C للخروج)
docker compose logs identity         # logs بتاعة سيرفر الـ identity
docker compose restart host          # إعادة تشغيل container واحد
docker compose down                  # إيقاف كله، والبيانات بتفضل
docker compose down -v               # إيقاف كله + مسح قواعد البيانات والشهادات والمفاتيح
```

---

<a id="5"></a>
## 5. جولة على كل ميزة: تدوس على إيه وتشوف إيه

الجولة دي شغالة في الطريقتين. لو أنا كاتب `alice` و `bob`، في وضع الـ containers تقدر تستخدم `dave` و `erin` و `frank` بدلهم (شوف كل خطوة).
عنوان البورتال: https://localhost:7000 (Aspire) أو https://portal.localhost:7000 (containers).

### 5.1 تسجيل دخول واحد لكل السيستمات (SSO)

1. افتح البورتال.
2. **المفروض تشوف:** المتصفح راح لوحده لصفحة الـ login على سيرفر الـ identity.
3. اكتب `alice` و `Passw0rd!` ودوس **Sign in**.
4. **المفروض تشوف:** رجعت للبورتال، واسم **Alice Admin** فوق على اليمين، وصفحة ترحيب بتقول "Pick a system on the left. You are already signed in to each one you have access to."
5. افتح System A وبعدين System B وبعدين Leave requests من القايمة الشمال.
6. **المفروض تشوف:** ولا سيستم منهم طلب منك تسجل دخول تاني. ده الـ SSO.

> اللي بيحصل ورا الكواليس: البورتال بيمسك الـ tokens على السيرفر، والمتصفح معاه cookie بس. كل سيستم بيوصله المستخدم بالطريقة اللي يفهمها:
> System A و Leave requests بـ token مخصوص ليهم (token exchange)، System B بـ headers موقّعة، System C بـ API key.

### 5.2 الـ shell والـ micro-frontends

الـ shell هو الإطار الثابت: القايمة الشمال، الشريط اللي فوق (الجرس، زرار الثيم، **Sign-in methods**، **Sign out**)، والرسايل الصغيرة (toasts).

1. دوس **Leave requests**.
2. **المفروض تشوف:** الصفحة اتفتحت جوه الـ shell نفسه (مش iframe)، وفيها عنوان **Leave requests** وكارت الرصيد مكتوب فيه **annual days left**.
   ده micro-frontend: موديول اتحمّل وقت التشغيل من سيستم الإجازات (`/systems/leave-requests/remoteEntry.js`) واتركّب جوه الـ shell.
3. دوس زرار الثيم فوق (🌙 أو ☀️).
4. **المفروض تشوف:** الألوان اتقلبت في الـ shell وفي موديول الإجازات مع بعض، وكمان جوه System B لما تفتحه.

### 5.3 طلبات الإجازة (Leave requests) من الأول للآخر

قواعد السيستم: رصيد سنوي 21 يوم، والويك إند جمعة وسبت (مش بيتحسبوا من الأيام).

1. اعمل **Sign out**، وادخل بـ `bob` (أو `frank` في الـ containers).
2. افتح **Leave requests**. في جزء **Ask for leave**:
   - **Type**: اختار `Annual`
   - **From** و **To**: أيام شغل جاية (مش جمعة ولا سبت)
   - **Reason**: أي حاجة
   - دوس **Send request**
3. **المفروض تشوف:** رسالة صغيرة "Leave request sent — It is waiting for approval."، والطلب ظهر في جدول **History** وحالته `Pending`.
4. جرّب حاجة غلط: ابعت طلب بنفس التواريخ تاني. **المفروض تشوف:** رسالة غلط إن التواريخ متداخلة مع طلب تاني.
5. اعمل **Sign out**، وادخل بـ `alice` (أو `erin` في الـ containers).
6. افتح **Leave requests** ← تبويب **To approve**.
7. **المفروض تشوف:** طلب bob تحت **Waiting for a decision**، وجنبه **Approve** و **Reject**. دوس **Approve**.
8. اعمل **Sign out**، وادخل بـ `bob` تاني.
9. **المفروض تشوف:** الجرس فوق عليه رقم، ولما تفتحه هتلاقي إشعار بالقرار. وفي **History** الطلب بقى `Approved`.

> لاحظ: عنوان الصفحة بيتغير مع التبويبات (`#/leave-requests` و `#/leave-requests/approvals`)، فزرار Back في المتصفح شغال، وتقدر تبعت لينك تبويب معين لحد.

### 5.4 System B: سيستم قديم جوه iframe

1. ادخل بـ `alice` وافتح **System B**.
2. **المفروض تشوف:** صفحة System B جوه إطار (iframe) جوه البورتال، ومكتوب فيها إنك داخل "through the portal". وطول الإطار على قد المحتوى بالظبط.
3. لو فيه زرار **Archive** دوس عليه. **المفروض تشوف:** رسالة نجاح صغيرة طالعة من الـ shell (مش من جوه الـ iframe)، ومكتوب فيها System B.
4. دوس اللينك **Ask for leave** اللي جوه صفحة System B.
5. **المفروض تشوف:** البورتال نقلك لـ **Leave requests**.

> System B بيربط مستخدم البورتال بحساب عنده بالإيميل، وعنده حسابين بس: لـ `alice` و `bob`.
> لو فتحته بـ `dave` أو `erin` أو `frank` هيقولك "Your portal account is not linked to a System B account. Ask an administrator."، وده متوقع مش غلط.
>
> ده الـ "iframe bridge": سكربت صغير واحد (`/portal-bridge/v1.js`) خلّى السيستم القديم يستخدم ثيم البورتال والـ toasts والتنقل.
> وللمقارنة: افتح **System A**، هيفتح في iframe عادي من غير الـ bridge.

### 5.5 كل واحد بيشوف سيستماته بس

1. ادخل بـ `carol`.
2. **المفروض تشوف:** في القايمة **System C** بس.
3. اكتب في الـ address bar العنوان ده: `https://localhost:7000/#/leave-requests` (أو `https://portal.localhost:7000/#/leave-requests`).
4. **المفروض تشوف:** رسالة إن السيستم ده "is not one of your systems". والـ gateway نفسه بيرفض الـ requests بتاعته كمان، مش بس القايمة.

### 5.6 الإشعارات اللحظية (SignalR)

1. وانت داخل بأي مستخدم، دوس على الجرس فوق.
2. دوس **Send a test**.
3. **المفروض تشوف:** رسالة صغيرة "Test notification — Notifications reach this shell live over SignalR."
4. وكمان في 5.3: لما بتبعت طلب إجازة بتظهر رسالتين: واحدة من الموديول نفسه، وواحدة جاية من السيرفر لحظياً.

### 5.7 الـ Audit (سجل كل العمليات)

1. ادخل بـ `alice`.
2. افتح في نفس المتصفح: `https://localhost:7000/api/audit` (أو `https://portal.localhost:7000/api/audit`).
3. **المفروض تشوف:** JSON فيه `items`، كل واحد فيه `sourceSystem` و `action` و مين عمله. بعد جولة الإجازات هتلاقي `leave.submitted` و `leave.approved` جايين من `leave-requests`، و `user.sign_in` من الـ identity.
4. أو بشكل أحلى: من **Administration ← Activity** (الجزء الجاي).

> الـ events بتوصل خلال ثواني مش فوراً (كل سيستم بيحفظها الأول في قاعدة بياناته وبعدين بيبعتها). لو مش لاقي حاجة، استنى شوية وجرّب تاني.

### 5.8 صفحة الإدارة (Administration)

1. ادخل بـ `alice` (أو `dave` في الـ containers).
2. **المفروض تشوف:** لينك **Administration** في القايمة الشمال. (`bob` أو `erin` مش هيشوفوه.)
3. دوس عليه. **المفروض تشوف:** عنوان **Administration** وتلات صفحات:

**Systems:**
1. في صف **System B** دوس **Edit**.
2. غيّر **Name** لـ `System B (renamed)` ودوس **Save**.
3. **المفروض تشوف:** الاسم اتغير في القايمة الشمال على طول.
4. دوس **Edit** تاني ← **Back to configured**. **المفروض تشوف:** رجع `System B`.

**People:**
1. في الـ containers: ادخل بـ `erin` مرة الأول عشان يبقى ليها حساب، وبعدين ارجع بـ `dave`.
2. افتح **People**، اكتب `erin` في البحث ودوس **Search**، ودوس عليها.
3. **المفروض تشوف:** لوحة فيها **Ways to sign in** (مكتوب فيها `ldap`)، والأدوار بتاعتها، و checkbox **May sign in**. تقدر من هنا تدي أو تشيل أدوار، أو توقّف الحساب.

**Activity:**
1. افتح **Activity** ودوس **Filter**.
2. **المفروض تشوف:** جدول بكل الـ audit events، الأحدث فوق. هتلاقي `system.settings_changed` و `system.settings_reset` من تعديل System B. لو الجدول فاضي استنى ثواني ودوس **Filter** تاني.

**تغيير الأدوار بيوصل على طول (من غير ما الشخص يسجل دخول تاني):**

هتحتاج جلستين مع بعض، فافتح نافذة InPrivate في Edge (**Ctrl+Shift+N**) أو Incognito في Chrome.

1. في النافذة العادية ادخل بـ `alice` (أو `dave` في الـ containers).
2. في نافذة الـ InPrivate ادخل بـ `bob` (أو `frank` في الـ containers). **المفروض تشوف** في قايمته Leave requests و System A و System B بس.
3. في نافذة الأدمن: **Administration ← People**، دوّر على `bob` (أو `frank`) ودوس عليه.
4. علّم على `system-c-user` ودوس **Save access**.
5. ارجع لنافذة bob من غير ما تعمل أي حاجة. **المفروض تشوف:** رسالة صغيرة "Your access changed — Your menu now shows what you can open."، و **System C** ظهر في القايمة.
6. ارجع للأدمن، شيل العلامة من `system-c-user` ودوس **Save access**. **المفروض تشوف:** System C اختفى من قايمة bob على طول.

> - الأدوار اللي بتديها هنا بتفضل على الحساب، جنب الأدوار اللي جاية من الـ directory أو الـ provider.
> - لو قفلت الحساب (شلت **May sign in**)، جلسته المفتوحة بتنتهي مع أول request بعدها.

### 5.9 تسجيل الدخول بحساب الشركة والشركاء (الـ containers بس)

**حساب الشركة (LDAP):**
1. اعمل **Sign out**. في صفحة الدخول تحت **Company account** ادخل بـ `dave` و `Passw0rd!`.
2. **المفروض تشوف:** **Dave Director** فوق، والقايمة فيها Leave requests و System A و System B (مفيش System C لأنه مش في جروب ليه).
3. جرّب `erin` بباسورد غلط. **المفروض تشوف:** "The user name or password is not right."

**Partner sign-in:**
1. اعمل **Sign out** ودوس **Sign in with Partner sign-in**.
2. **المفروض تشوف:** صفحة الـ provider التجريبي (`idp.localhost:7300`) فيها Pat Partner و Sam Supplier. دوس **Sign in as Pat Partner**.
3. أول مرة: **المفروض تشوف** صفحة **First time here?**. دوس **Continue as a new user** (أو اربطه بحساب موجود بإنك تسجل دخول بيه).
4. **المفروض تشوف:** **Pat Partner** فوق، و System A في القايمة.

**Sign-in methods:**
1. دوس **Sign-in methods** فوق.
2. **المفروض تشوف:** صفحة على سيرفر الـ identity (`/account/links`) عنوانها **How you sign in**، فيها طرق الدخول المربوطة بحسابك، وتقدر تربط طريقة تانية أو تشيل واحدة (مش آخر واحدة).

### 5.10 القفل بعد الباسوردات الغلط

بعد 5 باسوردات غلط لنفس اسم المستخدم خلال 15 دقيقة، الاسم ده بيتقفل 15 دقيقة، حتى لو كتبت الباسورد الصح بعدها.
جرّبها بـ `carol` عشان ماتقفلش المستخدم اللي بتشتغل بيه.

1. اعمل **Sign out**.
2. ادخل بـ `carol` وأي باسورد غلط، 4 مرات. **المفروض تشوف** كل مرة: "The user name or password is not right."
3. المرة الخامسة غلط. **المفروض تشوف:** "The user name or password is not right. After too many wrong passwords this user name is locked for 15 minutes."
4. دلوقتي اكتب الباسورد الصح `Passw0rd!`. **المفروض تشوف:** "Too many wrong passwords for this user name. Please try again in 15 minutes."
5. ادخل بـ `alice` عادي. **المفروض تشوف:** دخلت، لأن القفل على اسم المستخدم بس مش على جهازك.
6. لو فتحت **Administration ← Activity** هتلاقي `user.locked_out` و `user.sign_in` الفاشلة ومعاها السبب.

> - الباسورد الصح قبل ما توصل للخامسة بيمسح العدّ اللي فات.
> - وفيه حد تاني: 30 محاولة باسورد في الدقيقة من نفس العنوان، بعدها الرد بيبقى "Too many sign-in attempts from your network. Please wait a minute and try again."
> - الأرقام دي متعرّفة في `src/Identity/HostPortal.Identity/appsettings.json` تحت `SignInLimits`، وشرحها في الـ README تحت "Wrong passwords".
> - القفل بيخلص لوحده بعد 15 دقيقة. شوف [مشكلة 8.12](#812).

---

<a id="6"></a>
## 6. الـ frontend بقى Vue: لو عندك نسخة قديمة، وتقرا الكود منين

من يوم ما PR 7 اتعمله merge، الـ shell وموديول الإجازات بقوا مكتوبين بـ **Vue 3** بدل React. الأوامر هي هي، والبورتال بنفس الشكل والسلوك.

### لو كنت بنيت الـ frontend قبل كده (لما كان React)

بعد `git pull` لازم تنزّل الـ packages من جديد، لأن React اتشال وVue اتحط مكانه:

```powershell
cd C:\src\host-portal\src\Frontend
npm ci
npm run build
cd ..\..
```

**المفروض تشوف:** `✓ built in ...` تلات مرات زي خطوة 3.1.

ولو بتستخدم الـ containers: `docker compose up --build -d` (الـ `--build` مهم عشان يبني الصور بالكود الجديد).

> لو ماعملتش `npm ci`، ممكن الـ build يقع بـ errors عن packages مش موجودة زي `vue` أو `@vitejs/plugin-vue`.

### فين الكود

| الفولدر | فيه إيه |
|---|---|
| `src/Frontend/apps/shell/src` | الـ shell: `App.vue` والقايمة والشريط اللي فوق والـ toasts، وصفحات الإدارة تحت `components/admin` |
| `src/Frontend/apps/leave-requests/src` | موديول الإجازات: `App.vue` و `MyRequests.vue` و `ApprovalsList.vue`، و `mount.ts` اللي الـ shell بيناديه |
| `src/Frontend/packages/portal-sdk` | العقد بين الـ shell والسيستمات، والـ iframe bridge |

كل ملف `.vue` فيه تلات أجزاء: `<script setup lang="ts">` (الكود)، و `<template>` (الـ HTML)، و `<style>`.
فيه شرح أطول بالترتيب اللي تقرا بيه الكود في `docs/ARCHITECTURE.md` تحت **"Reading the front-end code (Vue)"**.

---

<a id="7"></a>
## 7. تشغيل الاختبارات

### اختبارات الـ backend (.NET)

من `C:\src\host-portal`:

```powershell
dotnet test
```

**المفروض تشوف** (على main):
```
Passed!  - Failed: 0, Passed: 132, ... HostPortal.UnitTests.dll
Passed!  - Failed: 0, Passed:  27, ... HostPortal.IntegrationTests.dll
```
الـ integration tests بتشغّل سيرفر الـ identity و System A وغيرهم جوه الذاكرة، فمش محتاج تشغّل حاجة قبلها.

### اختبارات الـ frontend

```powershell
cd src\Frontend
npm test
npm run typecheck
```

**المفروض تشوف:** `Tests  43 passed (43)`، والـ typecheck (بيستخدم `vue-tsc` وبيفحص الـ templates كمان) يخلص من غير errors.

### اختبارات المتصفح (end-to-end بـ Playwright)

دي بتفتح متصفح حقيقي وبتعمل الجولة اللي في الجزء 5 لوحدها. لازم البورتال يكون شغال الأول.

مرة واحدة بس، نزّل المتصفح:

```powershell
cd C:\src\host-portal\src\Frontend
npx playwright install chromium
```

**ضد تشغيل Aspire:**

```powershell
$env:PORTAL_URL = "https://localhost:7000"
npm run e2e
```

**المفروض تشوف:** `7 passed` و `6 skipped` (الـ 6 دول محتاجين الـ directory والـ partner اللي في الـ containers بس).

**ضد الـ containers:**

```powershell
$env:COMPANY_SIGNIN = "1"
$env:PORTAL_URL = "https://portal.localhost:7000"
npm run e2e
```

**المفروض تشوف:** `13 passed`.

> - `$env:...` ده أسلوب PowerShell لتعريف متغير. بيفضل لحد ما تقفل الـ terminal.
>   عشان ترجع لـ Aspire بعدها: `Remove-Item Env:COMPANY_SIGNIN`.
> - الاختبار اللي بيعمل admin بيغيّر اسم System B وبيرجّعه، فماتستغربش لو شفته في الـ Activity.

### الـ CI على GitHub

كل PR على `main` بيشغّل نفس الاختبارات دي لوحده (الملف `.github/workflows/ci.yml`). تشوف النتيجة في تبويب **Checks** في الـ PR أو تبويب **Actions** في الـ repo.

---

<a id="8"></a>
## 8. مشاكل شائعة وحلها

### 8.1 `set: -: invalid option` أو `cd: $'./..\r'` لما تشغّل `new-env.sh`
**السبب:** الملف اتحوّل لنهايات سطور Windows (CRLF) وقت الـ clone.
**الحل:** امسح الفولدر واعمل clone تاني بـ `-c core.autocrlf=false` زي [خطوة 2.1](#2).
أو جوه الـ repo الموجود (لو مفيش تعديلات عندك):
```powershell
git config core.autocrlf false
git rm --cached -r -q .
git reset --hard
```

### 8.2 البورتال بيقول إن الـ shell ماتبناش
**الحل:** `cd src\Frontend` ← `npm ci` ← `npm run build`، وبعدين أعد تشغيل Aspire.

### 8.3 Aspire بيقع أو `redis` مش بيقوم
**السبب:** Docker Desktop مقفول.
**الحل:** افتح Docker Desktop واستنى **Engine running**، وشغّل الأمر تاني.

### 8.4 المتصفح بيقول "Your connection is not private"
- **في Aspire:** شغّل `dotnet dev-certs https --trust` ودوس **Yes**، واقفل المتصفح وافتحه تاني.
  لو لسه: `dotnet dev-certs https --clean` وبعدين `dotnet dev-certs https --trust`.
- **في الـ containers:** اعمل [خطوة 4.3](#4).

### 8.5 `address already in use` أو port 7000/7001 مشغول
**السبب:** حاجة تانية شغالة على نفس الـ port، غالباً الطريقة التانية من التشغيل.
**الحل:** وقّف Aspire بـ **Ctrl+C**، أو وقّف الـ containers بـ `docker compose down`.
تعرف مين ماسك الـ port كده: `netstat -ano | findstr :7000` (آخر رقم هو الـ PID، شوفه في Task Manager).

<a id="86"></a>
### 8.6 عايز أسرار جديدة، أو التطبيقات بقت مش قادرة تكلّم PostgreSQL أو تفتح الشهادات بعد ما غيّرت `.env`
**السبب:** الباسوردات القديمة متخزنة جوه الـ volumes (قاعدة البيانات والشهادات اتعملوا بيها أول مرة).
**الحل:** امسح كله وابدأ من جديد (ده بيمسح البيانات):
```powershell
docker compose down -v
Remove-Item .env
```
وبعدين `bash deploy/new-env.sh` من Git Bash، و `docker compose up --build -d`، واعمل خطوة 4.3 تاني لأن الـ CA اتغير.

### 8.7 `required variable LDAP_ADMIN_PASSWORD is missing a value: run deploy/new-env.sh first`
(أو نفس الرسالة لـ `PARTNER_IDP_CLIENT_SECRET` أو أي متغير تاني)
**السبب:** مفيش `.env`، أو `.env` قديم اتعمل قبل ما تتضاف المتغيرات دي.
**الحل:** لو مفيش `.env` اعمل خطوة 4.1. لو موجود وقديم، اعمل الحل اللي في 8.6.

### 8.8 سطور `ERROR` في الـ logs بتاعة PostgreSQL أول تشغيل
في `docker compose logs postgres` ممكن تشوف السطر ده مرة أو اتنين:
```
ERROR:  relation "__EFMigrationsHistory" does not exist
```
ده طبيعي: كل تطبيق أول ما يقوم بيسأل الأول عن جدول الـ migrations قبل ما يعمله. مش محتاج تعمل حاجة.

> المشكلة القديمة بتاعة `database "portal" already exists` اتحلت في PR 8 (اتشال السطر ده من `deploy/postgres/init.sql`)، وجرّبت تشغيل جديد من الصفر والسطر ده ماظهرش.

### 8.9 تطبيق من التطبيقات فضل يعيد تشغيل نفسه (Restarting)
شوف السبب في الـ logs: `docker compose logs identity` (غيّر الاسم حسب التطبيق).
أول تشغيل عادي تشوف شوية errors زي `database "orders" does not exist` في الثواني الأولى وقت ما PostgreSQL لسه بيجهّز نفسه، والتطبيقات بتكمّل بعدها.

### 8.10 الـ e2e tests مش قادرة توصل لـ `portal.localhost`
المتصفح بيعرف `*.localhost` لوحده، بس لو حاجة غير المتصفح (زي `curl`) مش قادرة توصل، ضيف السطر ده في `C:\Windows\System32\drivers\etc\hosts` (لازم تفتح Notepad بـ **Run as administrator**):
```
127.0.0.1 portal.localhost identity.localhost idp.localhost
```

### 8.11 عايز أبدأ وضع التطوير من الصفر (بيانات نضيفة)
في وضع Aspire، كل تطبيق بيحفظ بياناته في ملف SQLite جوه فولدر المشروع بتاعه (`*.db`). وقّف Aspire وامسحهم:
```powershell
Get-ChildItem -Recurse -Include *.db,*.db-shm,*.db-wal -Path src | Remove-Item
```
(الملفات دي في `.gitignore`، ومش هتأثر على الكود.)

<a id="812"></a>
### 8.12 "Too many wrong passwords for this user name"
**السبب:** اسم المستخدم ده اتكتب له 5 باسوردات غلط خلال 15 دقيقة، فاتقفل (شوف [5.10](#5)).
**الحل:** استنى 15 دقيقة، أو ادخل بمستخدم تاني في الوقت ده. القفل على الاسم بس، فالمستخدمين التانيين شغالين عادي.
لو عايز تغيّر الأرقام دي وانت بتجرّب، عدّل `SignInLimits` في `src/Identity/HostPortal.Identity/appsettings.json` (مثلاً `"MaxFailures": 0` بيلغي القفل)، وأعد تشغيل Aspire.

### 8.13 "Too many sign-in attempts from your network"
**السبب:** اتبعت أكتر من 30 باسورد في دقيقة من نفس الجهاز (ده بيحصل غالباً لو بتجرّب كتير ورا بعض).
**الحل:** استنى دقيقة وجرّب تاني.

---

<a id="9"></a>
## 9. إيه اللي اتجرّب وإيه اللي ماتجربش

**اتجرّب فعلاً على main** (على Linux، 20 ديسمبر 2026، بعد PR 10):
- `npm ci` و `npm run build` و `dotnet build` (0 warnings).
- `dotnet test`: ‏132 unit + ‏27 integration، كلهم نجحوا. `npm test`: ‏43 نجحوا، والـ typecheck نضيف.
- **Aspire** (`dotnet run --project src/AppHost/HostPortal.AppHost`): الـ 6 تطبيقات + Redis قاموا على نفس الـ ports اللي في الجدول، والـ dashboard على https://localhost:17000 بلينك `login?t=`. واختبارات المتصفح: 7 نجحوا (و 6 متخطيين زي ما هو متوقع). وجرّبت كمان تغيير دور `bob` من صفحة People وهو مفتوح (5.8)، والقفل بعد 5 باسوردات غلط لـ `carol` بنفس الرسايل المكتوبة في 5.10.
- **Docker Compose** من الصفر (`down -v` ← `bash deploy/new-env.sh` ← build ← up): كل الـ containers قامت، وماظهرش خطأ `database "portal" already exists`، واختبارات المتصفح مع `COMPANY_SIGNIN=1`: ‏13 من 13 نجحوا. وجرّبت تغيير دور `frank` بـ `dave` وهو مفتوح.
- مفيش متغيرات جديدة في `.env` من PR 7 و 8 و 9، فـ `.env` القديم شغال زي ما هو.
- اتأكدت إن `new-env.sh` بيقع لو الملف فيه CRLF (عشان كده خطوة 2.1)، وإن ملف الـ LDAP مش بيتأثر بـ CRLF (اتجرّب يوم 17 ديسمبر).

**ماتجربش** (مفيش Windows هنا):
- أي حاجة خاصة بـ Windows: Docker Desktop، Git Bash، PowerShell، نافذة `dotnet dev-certs https --trust`، `certutil`، وتثبيت الشهادة في Chrome/Edge/Firefox.
- Firefox و Safari (الاختبارات اتعملت على Chromium بس).
- أوقات التحميل والبناء على جهازك.

لو أي خطوة طلعتلك حاجة غير اللي مكتوب في "المفروض تشوف"، ابعتلي اللي ظهر عندك وأنا أساعدك.
