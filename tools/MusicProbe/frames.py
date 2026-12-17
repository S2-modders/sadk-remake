"""Per load phase of a probe run: the long main-thread frames and the loaders' work items per second.

usage: frames.py EVENTS.log ...
"""
import sys
for name in sys.argv[1:]:
    evs=[l.split(None,2) for l in open(name) if l.startswith("EVT")]
    phase=None; start=0; stats={}
    for _,ns,what in evs:
        ns=int(ns); what=what.strip()
        if what.startswith("begin "): phase=what[6:]; start=ns; stats.setdefault(phase,[0,0.0,0,0.0])
        elif what.startswith("long-frame") and phase: st=stats[phase]; st[0]+=1; st[1]=max(st[1],float(what.split()[1]))
        elif what.startswith("throughput") and phase: p=what.split(); stats[phase][2]=int(p[2]); stats[phase][3]=(ns-start)/1e9
    print(f"== {name}")
    for k,(n,mx,items,secs) in stats.items():
        if k.startswith("load"): print(f"  {k:15s} frames>50ms {n:3d} longest {mx:7.1f} ms  loader items/s {items/secs:7.0f}  ({secs:.1f} s)")
