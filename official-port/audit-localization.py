"""Inventory UI source fragments; unmatched fragments include names and templates.

This is a review aid, not a translation coverage test. Compiled-page/Loaded,
selector, notification and user-content regression checks live in Features.Tests.
Run from any directory; the report is local and never contains runtime settings.
"""
import html,json,re
from pathlib import Path
root=Path(__file__).resolve().parent.parent
source=root/'upstream/Plain Craft Launcher 2'
catalog=json.loads((source/'Resources/Presentation.en.json').read_text(encoding='utf-8-sig'))
normalize=lambda s:html.unescape(s).replace('\r\n','\n').replace('\r','\n').strip()
keys={normalize(k) for k in catalog}
missing={}; occurrences=[]
for path in source.rglob('*'):
    if any(p in ('bin','obj') for p in path.parts) or path.suffix not in ('.xaml','.vb'):continue
    text=path.read_text(encoding='utf-8-sig')
    for number,line in enumerate(text.splitlines(),1):
        if line.lstrip().startswith("'"):continue
        # Only caption-like XAML attributes and VB display sinks; no config keys,
        # logger messages, protocol values, paths or arbitrary application strings.
        literals=[]
        if path.suffix=='.xaml':literals=re.findall(r'(?:Text|Title|Content|ToolTip|HintText|Info|Header|Description)="([^"]*)"',line)
        elif re.search(r'(?:\.Text|\.Title|\.Content|\.ToolTip|\.HintText|\.Info|\.Header|\.Description)\s*=|MyMsgBox\(|\bHint\(|Tags.Add\(|Warnings.Add\(|New Run\(',line,re.I):
            literals=[s.replace('""','"') for s in re.findall(r'"((?:[^"]|"")*)"',line)]
        for value in literals:
            if not re.search('[\u4e00-\u9fff]',value):continue
            item={'path':str(path.relative_to(root)).replace('\\','/'),'line':number,'text':value}
            occurrences.append(item)
            if normalize(value) not in keys:missing.setdefault(value,[]).append(item)
report={'files_scanned':sum(1 for p in source.rglob('*') if p.suffix in ('.vb','.xaml') and not any(x in ('bin','obj') for x in p.parts)), 'ui_occurrences':len(occurrences),'catalog_entries':len(catalog),'missing':missing}
(root/'evidence').mkdir(exist_ok=True)
(root/'evidence/localization-source-audit.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({k:v for k,v in report.items() if k!='missing'},ensure_ascii=False))
print('Unmatched unique source fragments (includes names, expressions and concatenations):',len(missing))
for text,uses in missing.items():
    if any(x['path'].endswith('.xaml') for x in uses):print(json.dumps(text,ensure_ascii=False))
