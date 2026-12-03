# -*- coding: utf-8 -*-
"""汉化剩余的错误弹窗与状态提示。"""

from pathlib import Path

p = Path('src/OpenSteps.App/MainWindow.xaml.cs')
s = p.read_text(encoding='utf-8')

pairs = [
    ('Recording could not start:', '无法开始录制：'),
    ('Export failed:', '导出失败：'),
    ('Could not open saved sessions:', '无法打开已保存的录制：'),
    ('Screenshot could not be imported:', '截图导入失败：'),
    ('Screenshot could not be pasted:', '截图粘贴失败：'),
    ('Screenshot could not be edited:', '截图编辑失败：'),
    ('Screenshot could not be cropped:', '截图裁剪失败：'),
    ('Saved session:', '已保存的录制：'),
    ('Focused UI Automation failed:', '焦点元素识别失败：'),
    ('"OpenSteps", WinForms.MessageBoxButtons.OK', '"步骤记录器", WinForms.MessageBoxButtons.OK'),
]

for en, zh in pairs:
    if en in s:
        s = s.replace(en, zh)
        print('替换:', en)
    else:
        print('未找到:', en)

p.write_text(s, encoding='utf-8')
