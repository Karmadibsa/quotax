"""Faux moteur pour les tests de l'îlot : des comptes fictifs, aucun vrai profil.

Imprime un état JSON au démarrage, puis un autre à chaque ordre {"do": "scenario", "name": ...}.
"""
import json
import sys
import threading
import time

LOCK = threading.Lock()


def account(app, name, running, left, **more):
    return {"app": app, "name": name, "label": name, "original": name, "short": name, "icon": "", "pids": [1000 + len(name)] if running else [],
            "running": running, "loading": False, "issue": "", "signed_out": False, "stale": "", "busy": 0, "waiting": 0, "idle": 1 if running else 0,
            "limits": [{"label": "5 h", "left": left, "reset": "2 h", "main": True, "pace": None},
                       {"label": "7 j", "left": 80, "reset": "3 j", "main": False, "pace": None}], **more}


def state(scenario):
    accounts = [account("claude", "Alice", True, 70), account("codex", "Bob", True, 40), account("claude", "Carole", scenario != "gone", 15)]
    events = [{"id": 1, "app": "claude", "name": "Alice", "kind": "low", "label": "5 h", "group": "", "level": 10,
               "text": "Alice : 5 % restants"}] if scenario == "alert" else []
    accounts[0]["limits"][0]["left"] = 5 if scenario == "alert" else 70
    return {"version": "test", "update": None, "history": "", "close_hidden": True, "restored": 0, "offer_relaunch": False, "saving": False,
            "fresh": "", "fetching": False, "interrupted": False, "status": {"id": 1, "text": "", "level": "ok"}, "question": None,
            "diagnostic": None, "diagnosing": False, "alerts": {"events": events, "windows": False},
            "apps": [{"key": "claude", "display": "Claude", "accounts": [accounts[0], accounts[2]]},
                     {"key": "codex", "display": "Codex", "accounts": [accounts[1]]}]}


def show(scenario):
    with LOCK:
        print(json.dumps(state(scenario)), flush=True)


def beat():
    while True:
        time.sleep(2)
        with LOCK:
            print(json.dumps({"beat": 1}), flush=True)


threading.Thread(target=beat, daemon=True).start()
show("base")
# Comme backend.py : .NET peut faire précéder la première ligne d'un BOM UTF-8, qui ferait perdre cet ordre.
for line in sys.stdin.buffer:
    try:
        order = json.loads(line.decode("utf-8-sig"))
    except ValueError:
        continue
    if order.get("do") == "scenario":
        show(order.get("name", "base"))
