"""Standalone Qt Widgets form with no submission or persistence."""
from pathlib import Path
import sys

lib = Path(__file__).resolve().parents[2] / "bin" / "compat" / "qt" / "packages"
if not lib.is_dir():
    raise SystemExit("Run compat/qt/Prepare.ps1 first.")
sys.path.insert(0, str(lib))

from PySide6.QtWidgets import QApplication, QLabel, QLineEdit, QVBoxLayout, QWidget


def main():
    english = "--en" in sys.argv[1:]
    title, tip, search_label, user_label, password_label, length = (
        ("Sample form", "Fictional data only. Nothing will be submitted.",
         "Search", "Username", "Password", "Password length")
        if english else
        ("示例表单", "请只使用虚构数据。此窗口不会提交表单。",
         "搜索", "用户名", "密码", "密码长度")
    )
    app = QApplication([sys.argv[0]])
    window = QWidget()
    window.setWindowTitle("Qt · " + title)
    window.setMinimumWidth(380)
    window.setStyleSheet("""
        QWidget { background: #f7f9fd; color: #1f344e; font: 14px "Microsoft YaHei UI"; }
        QLineEdit { background: white; border: 1px solid #bdcde1; border-radius: 7px;
                    padding: 9px 11px; selection-background-color: #3566bc; }
        QLineEdit:focus { border: 2px solid #3264c0; padding: 8px 10px; }
    """)
    layout = QVBoxLayout(window)
    layout.setContentsMargins(30, 28, 30, 30)
    layout.setSpacing(6)
    heading = QLabel(title)
    heading.setStyleSheet("font-size: 24px; font-weight: bold;")
    layout.addWidget(heading)
    note = QLabel(tip)
    note.setWordWrap(True)
    note.setStyleSheet("font-size: 13px; color: #506881;")
    layout.addWidget(note)

    def field(caption, secret=False):
        layout.addSpacing(10)
        label = QLabel(caption)
        edit = QLineEdit()
        if secret:
            edit.setEchoMode(QLineEdit.EchoMode.Password)
        label.setBuddy(edit)
        layout.addWidget(label)
        layout.addWidget(edit)
        return edit

    field(search_label)
    field(user_label)
    password = field(password_label, secret=True)
    counter = QLabel(f"{length} 0")
    counter.setStyleSheet("color: #506881; font-size: 13px;")
    password.textChanged.connect(lambda text: counter.setText(f"{length} {len(text)}"))
    layout.addWidget(counter)
    layout.addStretch()
    window.resize(440, 450)
    window.show()
    return app.exec()


if __name__ == "__main__":
    sys.exit(main())
