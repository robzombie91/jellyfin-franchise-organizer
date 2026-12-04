"""BUG-006 follow-up (0.3.2.2): creates the page-one movie-only franchise "Delta Saga" (card in Movies, films hidden). Run after run_phase77.sh."""
from testlib import *
d = lambda x: x.replace("-", "").lower()
vf = {v["Name"]: d(v["ItemId"]) for v in get("/Library/VirtualFolders")}
ids = [m["Id"] for m in items("IncludeItemTypes=Movie") if m["Name"].startswith("Delta Saga ")]
assert len(ids) == 3, ids
c, res, raw, _ = create("Delta Saga", ids); assert c == 201, raw[:300]
fid = res["Franchise"]["Id"]
pres = lambda f, b: req("PUT", f"{ADMIN}/{f}/Presentation", body=b)
print(pres(fid, {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [vf["Movies"]]})[0])

# a second franchise whose name falls exactly between the last film of page 1 and the first of page 2 (page-boundary case)
page = get(f"/Items?userId={get('/Users')[0]['Id']}&ParentId={vf['Movies']}&IncludeItemTypes=Movie&Recursive=true&SortBy=SortName&Fields=SortName&Limit=2&StartIndex=99")["Items"]
last, first = page[0]["SortName"], page[1]["SortName"]
name = last + " a"
assert last < name < first, (last, name, first)
nu = [m["Id"] for m in items("IncludeItemTypes=Movie") if m["Name"] == "Nova Unrelated"]
c, res, raw, _ = create(name, nu); assert c == 201, raw[:300]
print("boundary franchise:", name, pres(res["Franchise"]["Id"], {"ShowInLibrary": True, "HideOriginals": True, "DisplayLibraryIds": [vf["Movies"]]})[0])
