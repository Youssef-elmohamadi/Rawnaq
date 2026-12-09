# Rawnaq — Design System

**Version:** 1.0  
**Target:** MVP / First Release

## 1. Design Philosophy
Modern Minimal SaaS; premium, professional and trustworthy. البساطة والوضوح وسهولة الاستخدام، وهوية موحدة للموقع التسويقي وواجهة العميل ولوحة الإدارة، دون زخارف أو مؤثرات مبالغ فيها.

## 2. Frontend Technologies
ASP.NET Core Razor Pages, Tailwind CSS, Alpine.js, Lucide Icons, CSS Animations, Reusable Razor Components and Partial Views.

## 3. Color System
| Token | Light | Dark |
|---|---|---|
| Primary | #2563EB | #60A5FA |
| Primary Hover | #1D4ED8 | — |
| Background | #F8FAFC | #0F172A |
| Surface | #FFFFFF | #1E293B |
| Text Primary | #0F172A | #F8FAFC |
| Text Secondary | #475569 | #CBD5E1 |
| Border | #E2E8F0 | #334155 |

Semantic colors: Success green; Error red; Warning orange; Information blue. استخدام Design Tokens مركزية والتحقق من التباين في الوضعين وعدم كتابة الألوان عشوائياً.

## 4. Typography
Cairo للعربية وInter للإنجليزية، باستضافة محلية. Caption 12px; Secondary 14px; Body 16px; Small Heading 18px; Section Heading 24px; Page Heading 32px. أرقام ثابتة العرض في التقارير والجداول المالية عند الحاجة.

## 5. Spacing System
شبكة 4px: 4، 8، 12، 16، 24، 32، 48، 64px. مسافات أكبر بين الأقسام الرئيسية.

## 6. Border Radius
Buttons and Inputs 8px; Cards 12px; Modals 16px; Badges fully rounded.

## 7. Buttons
Primary: خلفية زرقاء ونص عالي التباين. Secondary: سطح محايد بإطار واضح ونص بلون النص الأساسي. Tertiary: زر نصي. Destructive: أحمر للإجراءات الخطيرة. Sizes: Small 36px, Medium 44px, Large 48px. States: Default, Hover, Active, Focus, Disabled, Loading. منع تكرار إرسال الطلب أثناء التحميل.

## 8. Cards
خلفية بيضاء في الوضع الفاتح وكحلية في الداكن، حدود رفيعة وظلال خفيفة جداً ومسافات داخلية 16 أو 24px، دون مؤثرات زجاجية مبالغ فيها.

## 9. Forms and Inputs
ارتفاع افتراضي 44px، حدود رمادية رفيعة، إطار أزرق عند التركيز، عنوان واضح لكل حقل، رسائل خطأ أسفل الحقول دون تغير مفاجئ للتخطيط، دعم الحقول المطلوبة والاختيارية وRTL/LTR.

## 10. Icons
Lucide Icons، مقاسات 16 و20 و24px، Stroke Width 2px. الألوان حسب الوظيفة والحالة. وصف قابل للقراءة للأزرار التي تحتوي على أيقونة فقط.

## 11. Tables
عناوين أعمدة واضحة، بحث وفلترة وترتيب عند الحاجة، Status Badges، Pagination للقوائم الكبيرة، وتمرير أفقي على الشاشات الصغيرة عند الضرورة.

## 12. Empty States
أيقونة مناسبة وعنوان واضح ووصف مختصر وإجراء رئيسي عند توفره، مثل إنشاء مشروع جديد.

## 13. Loading States
Skeleton Screens مطابقة لشكل المحتوى، Progress Bars لمعالجة المنتجات، نسبة تقدم فعلية عند توفرها دون نسب وهمية، Loading Indicators للإجراءات القصيرة.

## 14. Feedback Components
Toast Notifications, Inline Validation Messages, Alerts, Confirmation Dialogs, Status Badges. تأكيد واضح قبل الإجراءات غير القابلة للتراجع.

## 15. Theme Management
Light Mode, Dark Mode, System Default من الإصدار الأول. حفظ اختيار المستخدم وتطبيقه دون وميض بصري عند تحميل الصفحة.

## 16. Animation
150–300ms للانتقالات المعتادة، CSS Animations and Transitions، احترام prefers-reduced-motion، تجنب الحركات غير الضرورية وعدم تعطيل التفاعل. التفاصيل في ANIMATIONS.md.

## 17. Accessibility
استهداف WCAG 2.2 AA، التنقل بلوحة المفاتيح، Focus States واضحة، عدم الاعتماد على اللون وحده، أسماء واضحة للعناصر التفاعلية، دعم قارئات الشاشة وتباين النصوص والألوان.

## 18. Responsive Design
Mobile, Tablet, Desktop؛ العربية والإنجليزية؛ RTL/LTR؛ CSS Logical Properties عند الإمكان. التفاصيل في RESPONSIVE.md.

## 19. Codex Implementation Rules
1. الالتزام بالـ Design System في جميع الواجهات.
2. استخدام Design Tokens مركزية.
3. إعادة استخدام المكونات المشتركة.
4. منع تكرار أكواد التصميم دون ضرورة.
5. عدم إضافة مكتبات واجهات جديدة دون موافقة.
6. اختبار المكونات في الوضع الفاتح والداكن.
7. اختبار الواجهات بالعربية والإنجليزية.
8. اختبار التوافق مع مختلف أحجام الشاشات.
9. عدم تغيير الهوية البصرية دون موافقة صاحب المشروع.
10. تحديث التوثيق عند اعتماد أي تغيير في نظام التصميم.

## 20. UI-R2 approved direction

Use the [UI-R1.2 references](design-references/ui-r1.2/README.md) for surface hierarchy, typography, and spacing. The shared stylesheet defines the accent surface, authentication panel, elevation, and control spacing. Use local SVG images for Lucide icons with theme-aware contrast. UI-R2.1 uses a three-option, labelled icon control for appearance and a matching segmented language control. Appearance is applied by activating an option in the existing preference form. Place password visibility inside the field at its logical end.
