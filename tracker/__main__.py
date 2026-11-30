"""python -m tracker            -> overlay (re-reads after every match)
python -m tracker link       -> sign in through the browser and store a device auth
python -m tracker unlink     -> remove the device auth from Epic and this PC
python -m tracker sync       -> one read, printed to the console
python -m tracker show INVENTORY.json CATALOG.json -> overlay from saved files, no account
"""
import json
import sys


def _files_reader(inv_path, cat_path):
    def read(module):
        inv = json.load(open(inv_path, encoding="utf-8"))
        cat = json.load(open(cat_path, encoding="utf-8"))
        return cat, inv.get("inventory", inv if isinstance(inv, list) else [])
    return read


def main(argv):
    cmd = argv[0] if argv else "overlay"
    if cmd == "link":
        import webbrowser
        from . import core

        def show(url):
            print("Confirm the sign-in in your browser:", url)
            webbrowser.open(url)
        print(f"Linked {core.link_in_browser(show)}.")
    elif cmd == "unlink":
        from . import core
        core.unlink()
        print("Device auth removed.")
    elif cmd == "sync":
        from . import core

        def out(col, changes, err):
            if err:
                print("Error:", err)
            if col:
                print(f"{col.module_name}: {col.owned}/{col.total}, mastered {col.mastered}, dust {col.dust}")
                for _, t in changes:
                    print("  ", t)
        core.Tracker(out).sync("cli")
    elif cmd == "show":
        from .overlay import Overlay
        Overlay(reader=_files_reader(argv[1], argv[2])).run()
    else:
        from . import win
        if not win.single_instance("FortniteSpriteTracker.overlay"):
            return  # already running: its tray icon is the way in
        from .overlay import Overlay
        Overlay().run()


if __name__ == "__main__":
    main(sys.argv[1:])
