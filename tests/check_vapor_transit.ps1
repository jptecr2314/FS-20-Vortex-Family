# Run the real transport kernel against the analytic solution at constant equilibrium.
# Test without Unity, including a stalled-flow step and zero liquid on a dry surface.
$ErrorActionPreference="Stop"
$src=[IO.File]::ReadAllText((Resolve-Path "$PSScriptRoot/../src/Fs20TVaporEnvelope.cs"))
$test=@'
namespace Japensou.NuclearOption.VortexConventional
{
    public static class VerifyTransit
    {
        public static void Check(){
            int cases=0;
            foreach(float duration in new float[]{0,.00004f,.0005f,.001f,.003f,.006f,.012f,.040f,.25f})
            foreach(int n in new int[]{1,2,4,8,16,32})
            foreach(float start in new float[]{0,.00001f,.001f,.006f})
            foreach(float target in new float[]{0,.00001f,.001f,.006f}){
                float next=start;
                var parcel=new Fs20TVaporEnvelope.DropletTransit(duration/n);
                for(int i=0;i<n;i++){
                    float previous=next;
                    next=parcel.Advance(next,target);
                    if(!(next>=Math.Min(previous,target) && next<=Math.Max(previous,target)))throw new Exception($"Out of bounds: {previous} -> {next}, target {target}, step {duration/n}");
                }
                double expected=target+(start-target)*Math.Exp(-duration/(start<target?.002:.006));
                if(Math.Abs(expected-next)>1e-7)throw new Exception($"Time subdivision: expected {expected}, got {next} after {n} substeps");
                cases++;
            }
            Console.WriteLine(cases+" transit cases passed");
        }
    }
}
'@
Add-Type -TypeDefinition ($src+$test)
[Japensou.NuclearOption.VortexConventional.VerifyTransit]::Check()
