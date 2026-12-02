#!/usr/bin/env python3
"""Link the C# code to the shaders in the graphify graph (graphify parses neither HLSL nor string-keyed uniforms).

    python Tools/graph_links.py          # adds the links to graphify-out/graph.json, rebuilds graph.html and GRAPH_REPORT.md

Idempotent: the links it adds carry _origin "cs_shader_link" and are replaced on every run. Run it after /graphify (--update).
Three kinds of link, always C# file -> shader file:
  shares_data_with  the C# sets a uniform ("_TrLook6" in SetVector/SetFloat/PropertyToID ...) that the shader declares
  loads_shader      the C# loads or finds the shader (LoadAsset<Shader>("TrailCapsules"), Shader.Find("RaymarchedPlumeTrails/SmokeVolume"))
  dispatches_kernel the C# runs a kernel of a compute shader (FindKernel("BakeWorley") / #pragma kernel BakeWorley)
Strings in comments are matched too (a mention is still a coupling); every link lists the names it was made from.
"""
import json, os, re, sys, collections
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "graphify-out"
# built-in Unity uniforms and names too common to say anything
STOP = {"_MainTex", "_Color", "_Time", "_CameraDepthTexture", "_ZBufferParams", "_ScreenParams", "_WorldSpaceCameraPos", "_LightColor0",
        "_MainTex_TexelSize", "_ProjectionParams", "_Cutoff", "_BumpMap", "_SpecColor", "_Glossiness", "_Metallic"}


def norm(p):
    return str(p).replace("\\", "/")


def main():
    g = json.loads((OUT / "graph.json").read_text(encoding="utf-8"))
    nodes = {n["id"]: n for n in g["nodes"]}
    links = [e for e in g["links"] if e.get("_origin") != "cs_shader_link"]
    deg = collections.Counter()
    for e in links:
        deg[e["source"]] += 1; deg[e["target"]] += 1

    # the file nodes: C# files ("X.cs" label) and one node per shader file
    cs_node = {}
    for n in g["nodes"]:
        sf = norm(n.get("source_file") or "")
        if sf.endswith(".cs") and (n.get("label") or "") == os.path.basename(sf) and n.get("file_type") == "code":
            cs_node[sf] = n["id"]
    shader_files = [p for p in ROOT.rglob("*") if p.suffix in (".shader", ".compute")
                    and not any(x in p.parts for x in ("Snapshots", "Releases", "obj", "bin", "graphify-out", "unity_meta"))]
    shader_node = {}
    for p in shader_files:
        rel = norm(p.relative_to(ROOT))
        cands = [n for n in g["nodes"] if norm(n.get("source_file") or "") == rel]
        if not cands:
            continue
        stem = p.stem.lower()
        ext = p.suffix.lstrip(".")
        order = [lambda n: n["id"] == "shaders_" + stem + ("_" + ext if ext == "compute" else ""),
                 lambda n: (n.get("label") or "").lower() == p.name.lower(),
                 lambda n: n["id"] in ("shaders_" + stem, "shaders_" + stem + "_shader", norm(rel).lower().replace("/", "_").rsplit(".", 1)[0]),
                 lambda n: p.name.lower() in (n.get("label") or "").lower() or (stem + " shader") in (n.get("label") or "").lower()]
        pick = None
        for f in order:
            hit = [n for n in cands if f(n)]
            if hit:
                pick = sorted(hit, key=lambda n: -deg[n["id"]])[0]
                break
        shader_node[rel] = (pick or sorted(cands, key=lambda n: -deg[n["id"]])[0])["id"]

    # what each shader declares / exposes
    info = {}
    for p in shader_files:
        rel = norm(p.relative_to(ROOT))
        if rel not in shader_node:
            continue
        t = p.read_text(encoding="utf-8", errors="replace")
        uniforms = set(re.findall(r"\b(_[A-Za-z]\w{2,})\b", t)) - STOP
        kernels = set(re.findall(r"#pragma\s+kernel\s+(\w+)", t))
        name = re.search(r'^\s*Shader\s+"([^"]+)"', t, re.M)
        info[rel] = {"u": uniforms, "k": kernels, "name": name.group(1) if name else None, "stem": p.stem}

    new = []
    for sf, cid in sorted(cs_node.items()):
        path = ROOT / sf
        if not path.exists():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        strings = set(re.findall(r'"([^"\n]{2,80})"', text))
        for rel, i in info.items():
            sid = shader_node[rel]
            def add(rl, names, key):
                if not names:
                    return
                new.append({"source": cid, "target": sid, "relation": rl, "confidence": "EXTRACTED", "confidence_score": 1.0,
                            "source_file": sf, "source_location": None, "weight": 1.0, "_origin": "cs_shader_link",
                            "metadata": {key: sorted(names)[:14], "count": len(names)}})
            su = strings & i["u"]
            add("shares_data_with", su if len(su) >= 2 else set(), "uniforms")      # one shared name is a coincidence
            loads = {s for s in strings if s == i["stem"] or (i["name"] and s == i["name"])}
            add("loads_shader", loads, "names")
            add("dispatches_kernel", {s for s in strings if s in i["k"]} if rel.endswith(".compute") else set(), "kernels")

    g["links"] = links + new
    (OUT / "graph.json").write_text(json.dumps(g, ensure_ascii=False), encoding="utf-8")
    kinds = collections.Counter(e["relation"] for e in new)
    print("links added:", len(new), dict(kinds))
    for e in sorted(new, key=lambda e: -e["metadata"]["count"])[:12]:
        print("  %-30s -> %-34s %-18s %s" % (nodes[e["source"]]["label"], nodes[e["target"]]["label"][:34], e["relation"], e["metadata"]["count"]))

    # rebuild the report and the page from the patched graph
    try:
        from networkx.readwrite import json_graph
        from graphify.cluster import score_all
        from graphify.analyze import god_nodes, surprising_connections, suggest_questions
        from graphify.report import generate
        from graphify.detect import detect
        G = json_graph.node_link_graph(g, edges="links")
        com = collections.defaultdict(list)
        for n, d in G.nodes(data=True):
            com[d.get("community", 0)].append(n)
        com = dict(com)
        labels = {c: G.nodes[v[0]].get("community_name") or ("Community %s" % c) for c, v in com.items()}
        det = detect(ROOT, gitignore=[])
        rep = generate(G, com, score_all(G, com), labels, god_nodes(G), surprising_connections(G, com), det, {"input": 0, "output": 0}, str(ROOT),
                       suggested_questions=suggest_questions(G, com, labels))
        (OUT / "GRAPH_REPORT.md").write_text(rep, encoding="utf-8")
        os.system('cd /d "%s" && graphify export html' % ROOT) if os.name == "nt" else os.system('cd "%s" && graphify export html' % ROOT)
    except Exception as e:  # the links in graph.json are the point; the report is a convenience
        print("report/html not rebuilt:", type(e).__name__, e)


if __name__ == "__main__":
    main()
