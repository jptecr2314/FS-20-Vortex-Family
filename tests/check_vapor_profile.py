"""Independent numeric regression for the FS-20 visible wing profile. No Unity dependencies."""
from math import exp, pi, sqrt
from pathlib import Path
import re
import sys

src = Path(__file__).resolve().parents[1] / "src"
model = (src / "Fs20TVaporEnvelope.cs").read_text()
driver = (src / "Fs20TVapor.cs").read_text()
particle = (src / "Fs20ManeuverVapor.cs").read_text()
for key in ("normalG-1.25f", "alpha-8f", "normalG-1.1f", "Depth=.30f", "1f-.85f*fade"):
    assert key in model, key
for key in ("Maneuver(local.z,density,radarAltitude,alpha,normalG)", "SheetOpacity(carryWater,chord,visibility)", "FlowCloud(gradualMist ? carryWater*GradualOpticalScale : carryWater,chord,visibility,layer.MidGain)", "fresh && visibility>0f", "float visibility=maneuver*gate"):
    assert key in driver, key
assert "UsesGradualMist(aircraft.definition.jsonKey)" in driver
assert "bool UsesGradualMist(string key) => Fs20VaporDriver.TemplateKey(key)!=null;" in driver
assert "transit.Advance(carryWater,cloud.Water) : Mathf.Max(cloud.Water,carryWater*retention)" in driver
assert "if(cloud.Pressure>0f && cloud.Temperature>0f)" in driver
assert "Fs20TVapor.VaporBody(aircraft)" in particle and "aircraft.accel - Physics.gravity" in particle
assert "ps.gameObject.SetActive(true)" in particle and "renderer.enabled = true" in particle
assert "Fs20TVaporEnvelope.Maneuver" in (src / "Fs20VaporEnvelope.cs").read_text()


def smooth(x):
    x = min(1, max(0, x))
    return x*x*(3-2*x)


def visibility(g, aoa, speed=200, h=1000, rho=1.225):
    if min(speed, rho, g) <= 0:
        return 0
    return (smooth((speed*sqrt(rho/1.225)-52)/52) * smooth((h-3)/7)
            * max(smooth((g-1.25)/3.75), smooth((aoa-8)/12)*smooth((g-1.1)/.9)))


def water(drop, rh):
    # Compare the same sea-level thermodynamic input on both revisions.
    def sat(k):
        c = k - 273.15
        return 611.21 * exp((18.678-c/234.5)*c/(257.14+c))
    p0 = 1.225*287.05*288.15
    p = max(.65*p0, p0-drop)
    t = 288.15*(p/p0)**(2/7)
    mix = .622*rh*sat(288.15)/(p0-rh*sat(288.15))
    def excess(k):
        return max(0, mix-.622*sat(k)/(p-sat(k)))
    lo, hi = 0, excess(t)
    for _ in range(6):
        mid = (lo+hi)/2
        if mid > excess(t+2490*mid):
            hi = mid
        else:
            lo = mid
    mass = (lo+hi)/2
    return mass*p/(287.05*(t+2490*mass))


def sheet(g, aoa, jump, old=False, rh=.85):
    depth, life, weight = (.6, .06, 1) if old else (.30, .018, visibility(g, aoa))
    carry = 0
    out = []
    for i in range(16):
        x = (i+.5)/16
        drop = jump/pi*sqrt((1-x)/x)
        carry = max(water(drop, rh), carry*exp(-4/15/200/life))
        taper = 1 if old else 1-.85*smooth((i/15-.16)/.84)
        out.append(weight*taper*(1-exp(-750*carry*depth)))
    return out


for speed in (0, 60, 100, 180, 300, 550):
    for g in (-5, 0, .5, 1, 1.25, 2, 4, 6, 12):
        for angle in (-5, 0, 4, 8, 11, 20):
            for h in (0, 2, 6, 2000):
                x = visibility(g, angle, speed, h)
                assert 0 <= x <= 1
                if g <= 1.1 or speed == 0 or h <= 3 or (g <= 1.25 and angle <= 8):
                    assert x == 0
assert visibility(6, 2) == 1 and visibility(2, 16) > visibility(2, 3)
assert not any(sheet(7, 17, 28000, rh=0))
assert visibility(6, 16, rho=0) == 0
assert visibility(6, 16, speed=-100) == 0
for g, angle, jump in [(1, 3, 4500), (2, 5, 9000), (4, 10, 18000), (7, 17, 31500)]:
    a, b = sheet(g, angle, jump, True), sheet(g, angle, jump)
    assert all(new <= old for new, old in zip(b, a))
    if g >= 4:
        assert b[0] > .2 and b[-1] < .16*b[0]
    print(f"{g}g synthetic, 4m chord, 200m/s, RH85%: front {a[0]:.3f}->{b[0]:.3f}, aft {a[-1]:.3f}->{b[-1]:.3f}, mean {sum(a)/16:.3f}->{sum(b)/16:.3f}")
# Profile, peak filter and presentation after an abrupt release.
profile = strength = shown = 1.
for tick in range(60):
    profile *= exp(-.04/.22)
    strength += (profile-strength)*(1-exp(-.04/.22))
    shown += (strength-shown)*(1-exp(-.04/.06))
    if shown < .003:
        break
assert tick < 55
print("Simulated renderer off after", round((tick+1)*.04, 2), "s")
if len(sys.argv)>1:
    # Historical logs contain no incidence. Test only the pull term.
    data = Path(sys.argv[1]).read_text(errors="replace")
    rows = re.findall(r"FS-20([CT]) vapor runtime: speed=([\d.]+) G=([-\d.]+).*?radarAlt=([\d.]+) density=([\d.]+)", data)
    assert rows
    for variant in ("C", "T"):
        vals = [visibility(float(g), 0, float(s), float(h), float(r)) for name,s,g,h,r in rows if name==variant]
        assert vals and min(vals)==0 and max(vals)>0
        print(variant, "historical inputs, AoA assumed 0:", len(vals), "samples,", vals.count(0), "zero demand, peak", round(max(vals),3))

# FS-20B curve samples from wingVapor_L (stock SmallFighter1).
# E reclaims the two donors. Only A selects the compact upper-skin maps.
from math import cos, radians
assert "Instantiate(" not in particle and "InnerLayer" not in particle
assert "sheets.Length != 2" in particle and "alphaThresholdVelocity" in particle
assert "wings.Length != 2" in (src / "FS20E/Fs20EVapor.cs").read_text()
assert "Math.Min(main.maxParticles, 20)" in particle
assert "MinMaxCurve(1.5f, 3f)" in particle and "size.enabled = false" in particle
assert "MinMaxCurve(.10f, .18f)" in particle and "strength * 80f" in particle
curve = {100: 199.808, 180: 15.369, 250: 10.306, 330: 10.306}


def wing(g, angle, speed):
    onset = curve[speed]
    demand = visibility(g, angle, speed*cos(radians(angle)))
    return demand*smooth((angle-.75*onset)/(.5*onset))


for speed in curve:
    assert wing(1, 22, speed) == 0
    assert wing(6, -10, speed) == 0
    assert wing(6, 5, speed) == 0
assert wing(6, 22, 100) == 0
assert 0 < wing(4, 12, 180) < wing(4, 12, 250)
assert wing(6, 20, 180) > .99
assert wing(6, 15, 330) > .99
routes = (src / "Fs20VaporDriver.cs").read_text()
assert "progressive=template!=null" in driver and "Fs20TVapor.HasTemplate(family)" in routes
for key in ("Fs20AirframeA.Key","Fs20AHSAirframe.Key","Fq20Airframe.Key","CKey","Fs20CHSAirframe.Key",
            "Fs20TAirframe.Key","Fs20NAAirframe.Key","Fs20EPlugin.ExKey","Fs20EPlugin.IsEFamily"):
    assert key in routes
assert "SmallFighter1" not in routes
assert "Fs20TVapor.InstallConventionalSurfaces(root,Fs20AirframeA.Key,hinges)" in particle
assert "rollRate*lateral" in driver and "Region(atPanel,reference,layer.StartFactor)" in driver
assert "FS20EX split upper" in (src / "Fs20VaporTrailing.cs").read_text()
assert "FS20NA split upper" in (src / "Fs20VaporTrailing.cs").read_text()
assert "BindWake(true)" in driver and "BindWake(false)" in driver
for speed in (80,140,235,310):
    for rate in (0,1,2,4,6):
        def factor(x):
            return max(.25,1-6.4*max(0,rate*x/speed))
        assert factor(-6)==factor(0)==1
        assert .25<=factor(6)<=factor(3)<=factor(1)<=1
assert "alphaThresholdVelocity = wingCurve" in (src / "FS20E/Fs20EVapor.cs").read_text()
assert "aircraft.definition.jsonKey==Fs20AirframeA.Key" in particle
assert "if(distributed)" in particle and "ps.Emit(" not in particle
assert "Fs20TVapor.HasPanel(panels[j-1])" in particle and "Fs20VaporDriver.Unregister(band)" in particle
for speed, ref in curve.items():
    for step in range(-20, 401):
        alpha=step/10
        root, middle, outer, tip = [smooth((alpha-ref*f+2.4)/4.8) for f in (.95,1.05,1.17,1.29)]
        assert 0<=tip<=outer<=middle<=root<=1
        if alpha<=7.38: assert root==0
        if alpha>=17 and speed>=250: assert tip==1
# Bound the error in extinction (not just water) on both sides of the
# condensation threshold. The dry / wet interval must use the exact solve.
assert "const int N=96" in model and "a.Water==0f && b.Water>0f" in model
span=.35*1.225*287.05*288.15
worst=0
for humidity in (0,.3,.6,.85,.95,1):
    table=[water(span*j/96,humidity) for j in range(97)]
    for j in range(2001):
        drop=span*j/2000
        exact=water(drop,humidity)
        i=min(95,int(96*j/2000))
        a,b=table[i:i+2]
        approx=exact if a==0 and b>0 else a+(b-a)*(96*j/2000-i)
        if exact==0: assert approx==0
        worst=max(worst,abs(exp(-225*approx)-exp(-225*exact)))
assert worst<.025,worst
print("Maximum absolute opacity error across 12006 pressure samples:",round(worst,5))

# Separate the latest cloud from the legacy sheet. At high load its peak
# should move away from the leading edge, with no cloud on a dry wing.
def cloud_profile(jump, rh, drive, gain, life):
    output=[]
    carry=0
    for i in range(16):
        station=(i+.5)/16
        z=i/15
        carry=max(water(jump/pi*sqrt((1-station)/station),rh),carry*exp(-4/15/200/life))
        x=drive*gain*(1-exp(-225*carry))*(.31+.69*smooth(z/.30))*(1-.31*smooth((z-.42)/.58))
        peak=x if x<.76 else .76+.235*(x-.76)/(.235+x-.76)
        output.append(peak*(1-.58*smooth((z*.82-.6)/.4)))
    return output

for gain,life in ((1.21,.036),(1.03,.030),(1.21*1.28,.028)):
    assert not any(cloud_profile(31000,0,1,gain,life))
    assert not any(cloud_profile(31000,.85,0,gain,life))
    mid=cloud_profile(31000,.85,.5,gain,life)
    high=cloud_profile(31000,.85,1,gain,life)
    assert all(0<=a<=b<1 for a,b in zip(mid,high))
    assert 2<=high.index(max(high))<=10
    assert high[0]<high[5] and high[-1]<high[5]
print("Cloud: dry, unloaded, onset and chordwise peak checks passed")
for hz in (15,25,30,45,60,90,144):
    front=tail=1.
    for _ in range(round(.25*hz)):
        front*=exp(-26/hz)
        tail*=exp(-15/hz)
    assert 0<front<tail<.055
volume = (src / "Fs20VaporVolume.cs").read_text()
scale = float(re.search(r"FlowScale = new Vector3\([^,]*,[^,]*,([.\d]+)f", volume)[1])
travel = float(re.search(r"Scale\(air,FlowScale\)\*\(dt\*([.\d]+)f", volume)[1])
for sign in (-1,1):
    phase=.998
    for _ in range(180):
        new=(phase-sign*230*scale*travel/60)%1
        assert sign*((new-phase+.5)%1-.5)<0
        phase=new
