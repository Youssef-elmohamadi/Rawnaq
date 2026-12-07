# StoreFlow — UI Specification

**Version:** 1.0  
**Target:** First Release  
**Reference:** DESIGN_SYSTEM.md

## 1. General UI Guidelines
الالتزام بالهوية البصرية والمكونات المشتركة، ودعم Light/Dark Mode والعربية والإنجليزية وRTL/LTR والكمبيوتر والتابلت والموبايل. توحيد حالات التحميل والأخطاء والنجاح والمحتوى الفارغ.

## 2. Public Marketing Website
- Navigation: شعار StoreFlow، الرئيسية، الأسعار، المقالات، الأسئلة الشائعة، تواصل معنا، تسجيل الدخول، إنشاء حساب، اللغة والمظهر.
- Home: Hero يوضح وظيفة المنصة، زر التسجيل، معاينة قبل وبعد، المميزات، خطوات الاستخدام، الباقات، الأسئلة الشائعة، دعوة نهائية للتسجيل، وتذييل بالروابط الأساسية والقانونية.
- Pricing: الباقات والأسعار وعدد Credits وآلية الاستهلاك وزر التسجيل وتوضيح عدم توفر الدفع الإلكتروني في الإصدار الأول.
- Contact: وسائل التواصل الرسمية ورابط تسجيل الدخول وفتح تذكرة دعم.
- FAQ: Accordion للأسئلة عن الحساب والرصيد والمعالجة والتصدير والخصوصية والأمان، مع إجابات واضحة وروابط للتفاصيل.
- Blog: بطاقات بصورة الغلاف والعنوان والوصف المختصر وتاريخ النشر، والبحث والتصنيفات وPagination عند الحاجة.
- Article: العنوان والغلاف والكاتب وتاريخ النشر ومدة القراءة والمحتوى ومقالات ذات صلة ودعوة للتسجيل، مع SEO ودعم اللغتين.
- Legal: Privacy Policy, Terms of Service, Refund Policy؛ مراجعة قانونية قبل الإطلاق.

## 3. Authentication UI
تسجيل الدخول، إنشاء حساب، تأكيد البريد، استرجاع وإعادة تعيين كلمة المرور، المصادقة الثنائية ورسائل التحقق والأخطاء.

## 4. Customer Dashboard
- Sidebar: Overview, Stores, Projects, Export History, Credits & Plans, Support, Account Settings. قابلة للطي، يمينًا بالعربية ويسارًا بالإنجليزية.
- Top Navigation: الرصيد، الإشعارات، اللغة، المظهر، قائمة الحساب.
- Overview: ملخص المتاجر والمشاريع وإحصائيات المنتجات والرصيد وحالات المعالجة وأحدث الأنشطة واختصارات الإجراءات.

## 5. Stores UI
عرض وإضافة وتعديل المتاجر وعرض المشاريع المرتبطة، وتأكيد الإجراءات غير القابلة للتراجع.

## 6. Projects UI
قائمة المشاريع والبحث والفلترة بالحالة والتاريخ والمتجر، وإنشاء مشروع ورفع المنتجات وتشغيل المعالجة ومراجعة النتائج والتصدير.

## 7. Project Details
Grid View افتراضي وTable View اختياري، بحث بالاسم أو SKU، صور مصغرة وحالة كل منتج ومقارنة قبل وبعد، شريط تقدم فعلي، إيقاف مؤقت، أسباب الفشل وإعادة محاولة العمليات الفاشلة دون خصم Credits إضافية لنفس العملية.

## 8. Export History
عرض عمليات التصدير وتاريخها والمشروع المرتبط والحالة وتنزيل الملفات المتوفرة.

## 9. Credits & Plans
الرصيد الحالي والباقات وطلب شراء الرصيد وأكواد الخصم وحالة طلبات الشراء وسجل الحركات وفلترتها بالتاريخ والنوع وتوضيح الدفع اليدوي.

## 10. Support Ticket System
قائمة التذاكر وإنشاء تذكرة ومحادثة داخلها وإرفاق الصور والملفات وتحديث الرسائل فورًا باستخدام SignalR وحفظ التاريخ وإشعارات داخل المنصة والبريد.

Ticket states: Open, Waiting for Support, Waiting for Customer, Resolved, Closed.

## 11. Account Settings
تعديل البيانات وكلمة المرور وإدارة المصادقة الثنائية وتفضيلات الإشعارات الاختيارية واللغة والمظهر وطلب حذف الحساب مع مهلة تراجع 14 يومًا وتنبيه بشأن الرصيد المتبقي.

## 12. Administration Panel
واجهة مستقلة بنفس الهوية، تعرض الأقسام حسب صلاحيات الموظف:
- Overview & Analytics
- Customers
- Employees & Permissions
- Stores & Projects
- Processing Operations
- Credits & Transactions
- Manual Payment Requests
- Plans & Packages
- Coupons & Promotions
- AI Providers & Usage Limits
- Support Tickets
- Blog Management
- Notifications
- System Settings
- Audit Logs
- Backup Management

Blog Management: إنشاء وتعديل المقالات والمسودات والنشر والجدولة والتصنيفات وصور الأغلفة والمحتوى العربي والإنجليزي وإعدادات SEO.

التفاصيل والصلاحيات في ADMIN_PANEL.md.

## 13. Shared UI States
Default, Loading, Empty, Error, Success, Disabled, Permission Denied. استخدام Skeleton Screens أثناء تحميل المحتوى وأشرطة تقدم فعلية أثناء المعالجة.

## 14. Implementation Rules
الالتزام بـ DESIGN_SYSTEM.md واستخدام Razor Pages والمكونات المشتركة وTailwind CSS وAlpine.js وLucide Icons. منع اختلاف المكونات دون مبرر. اختبار الصفحات باللغتين والمظهرين واحترام Reduced Motion. عدم إضافة خصائص خارج نطاق الإصدار الأول دون موافقة. الرجوع إلى UX.md وANIMATIONS.md وRESPONSIVE.md للتفاصيل المتخصصة.
