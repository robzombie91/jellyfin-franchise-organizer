"""Phase 0 runtime probes against the isolated test instance. Writes results to state.json."""
import hashlib, json, os, sys, uuid
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from jf import call

HERE = os.path.dirname(os.path.abspath(__file__))
STATE = os.path.join(HERE, "state.json")
st = json.load(open(STATE)) if os.path.exists(STATE) else {}
me, _ = call("GET", "/Users/Me"); UID = me["Id"]


def items(q):
    out, ms = call("GET", f"/Items?userId={UID}&{q}")
    return out, ms


def by_name(name, typ):
    out, _ = items(f"Recursive=true&IncludeItemTypes={typ}&SearchTerm={name.replace(' ', '%20')}&Fields=Path,ProviderIds")
    return [i for i in out["Items"] if i["Name"] == name][0]


def jf_id(typ, path):
    return uuid.UUID(bytes_le=hashlib.md5((typ + path).encode("utf-16-le")).digest()).hex


def snapshot():
    out, _ = items("Recursive=true&IncludeItemTypes=Episode,Movie,Series,Season&Fields=Path&EnableTotalRecordCount=false")
    return {i["Id"]: i.get("Path") for i in out["Items"]}


cmd = sys.argv[1]
if cmd == "counts":
    for t in ["Series", "Season", "Episode", "Movie"]:
        out, ms = items(f"Recursive=true&IncludeItemTypes={t}&Limit=0")
        print(t, out["TotalRecordCount"], f"{ms:.0f}ms")
    e = by_name("Saga One S1E1", "Episode")
    print("ID formula (case-sensitive path):", jf_id("MediaBrowser.Controller.Entities.TV.Episode", e["Path"]) == e["Id"], e["Path"])
    m = by_name("Saga Movie", "Movie")
    print("ID formula movie:", jf_id("MediaBrowser.Controller.Entities.Movies.Movie", m["Path"]) == m["Id"])

elif cmd == "snap":  # snap <label>
    st["snap_" + sys.argv[2]] = snapshot(); json.dump(st, open(STATE, "w")); print(len(st["snap_" + sys.argv[2]]), "items")

elif cmd == "diff":  # diff a b
    a, b = st["snap_" + sys.argv[2]], st["snap_" + sys.argv[3]]
    print("same ids:", len(set(a) & set(b)), "only before:", [a[i] for i in set(a) - set(b)], "only after:", [b[i] for i in set(b) - set(a)])

elif cmd == "prep":  # watched state + collection + playlist on Saga content
    s1e1, s1e2 = by_name("Saga One S1E1", "Episode"), by_name("Saga One S1E2", "Episode")
    call("POST", f"/UserPlayedItems/{s1e1['Id']}?userId={UID}")
    call("POST", f"/UserItems/{s1e2['Id']}/UserData?userId={UID}", {"PlaybackPositionTicks": 12_000_000})
    one, two, mov = by_name("Saga One", "Series"), by_name("Saga Two", "Series"), by_name("Saga Movie", "Movie")
    col, _ = call("POST", f"/Collections?name=Saga&ids={two['Id']},{mov['Id']},{one['Id']},{s1e1['Id']}")
    pl, _ = call("POST", "/Playlists", {"Name": "Saga order", "Ids": [s1e1["Id"], s1e2["Id"], mov["Id"]], "UserId": UID, "MediaType": "Video"})
    st.update(s1e1=s1e1["Id"], s1e2=s1e2["Id"], col=col["Id"], pl=pl["Id"], s1e1_path=s1e1["Path"]); json.dump(st, open(STATE, "w"))
    print("collection", col["Id"], "playlist", pl["Id"])

elif cmd == "check":  # inspect collection, playlist, user data for the Saga items
    out, _ = items(f"ParentId={st['col']}&Fields=Path")
    print("collection children:", [(i["Type"], i["Name"]) for i in out["Items"]])
    out, _ = call("GET", f"/Playlists/{st['pl']}/Items?userId={UID}")
    print("playlist entries:", [(i["Name"], i["Id"][:8]) for i in out["Items"]])
    for name in ["Saga One S1E1", "Saga One S1E2"]:
        e = by_name(name, "Episode"); ud = e["UserData"]
        print(name, e["Id"][:8], "played", ud["Played"], "pos", ud["PlaybackPositionTicks"], "same id as before:", e["Id"] in (st["s1e1"], st["s1e2"]))

elif cmd == "nextup":
    out, _ = call("GET", f"/Shows/NextUp?userId={UID}&Limit=5")
    print([(i["SeriesName"], i["Name"]) for i in out["Items"]])
