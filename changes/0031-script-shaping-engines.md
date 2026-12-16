---
kind: feature
packages: DotNetGE.Text
---
Script shaping beyond Latin. The shaping pipeline now selects a script shaper per run, as HarfBuzz does, and ships Hebrew, Arabic and Syriac (joining, positional forms and mark reordering), Thai and Lao (SARA AM decomposition) and the default shaper for Cyrillic, Greek, Armenian, Georgian and CJK text. Every engine ships only because its gate passes: its output for OFL fonts fetched by hash equals HarfBuzz 15.2.0's line for line, with no allowlisted differences. A script whose engine has not passed its gate (Indic, Khmer, Myanmar, Hangul and the Universal Shaping Engine scripts) is refused with `NotSupportedException` rather than shaped with the wrong engine. Context lookups that nest another context lookup now keep their own matched positions.
