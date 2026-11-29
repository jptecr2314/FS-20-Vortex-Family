using System;
using System.Linq;
using Japensou.NuclearOption.VortexConventional;
internal static class TestVariantPolicy
{
    static int checks;
    static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static int Main()
    {
        try {
            var digest=Enumerable.Range(0,32).Select(i=>(byte)i).ToArray();var nonce=new byte[16];
            string[] expected={"JP_FS20_A","JP_FS20_AHS","SmallFighter1","JP_FS20_CTOL","JP_FS20_CHS","JP_FS20_T","JP_FS20_NA"};
            Check(expected.SequenceEqual(Fs20VariantPolicy.Keys),"Stable variant-mask identities");
            for(int m=0;m<128;m++) {
                byte mask=(byte)m;Check(Fs20VariantPolicy.Valid(mask),"Valid bounded subset");
                for(int i=0;i<expected.Length;i++) {
                    Check(Fs20VariantPolicy.Enabled(mask,expected[i])==((m&(1<<i))!=0),"Independent toggle "+expected[i]);
                    Check(Fs20VariantPolicy.Selectable(mask,expected[i],true),"Owned cell stays selectable");
                }
                Check(Fs20VariantPolicy.Enabled(mask,"OtherAircraft")&&Fs20VariantPolicy.Enabled(mask,null),"Other definitions/native null validation untouched");
                var message=new Fs20CompatibilityMessage{Protocol=Fs20NetworkPolicy.Protocol,Phase=1,Variants=mask,Digest=digest,Nonce=nonce};
                var copy=Fs20CompatibilityMessage.Decode(message.Encode());Check(copy.Variants==mask,"Every host subset survives wire encoding");
                var client=new Fs20NetworkPolicy.ClientPolicy();client.Begin(digest);
                Check(client.Offer(Fs20NetworkPolicy.Protocol,digest,nonce,false,0,mask)&&!client.Active,"Host offer waits for native auth");
                Check(client.Authenticate(true)&&client.Variants==mask,"Host subset adopted");client.Reset();
                Check(!client.Active&&client.Variants==Fs20VariantPolicy.All,"No previous-host policy after disconnect");
                for(int ack=0;ack<128;ack++) {
                    var peer=new Fs20NetworkPolicy.Peer(digest);peer.Hello(Fs20NetworkPolicy.Protocol,digest);peer.NativeResult(true);
                    Check(peer.Offer(nonce,false,0,mask),"Host forms bounded policy");
                    Check(peer.Acknowledge(Fs20NetworkPolicy.Protocol,digest,nonce,false,0,(byte)ack)==(ack==m),"Client cannot change host subset");
                }
            }
            for(int bad=128;bad<256;bad++) {
                Check(!Fs20VariantPolicy.Valid((byte)bad),"Unknown mask bit rejected");
                var packet=new Fs20CompatibilityMessage{Protocol=Fs20NetworkPolicy.Protocol,Phase=1,Digest=digest,Nonce=nonce}.Encode();packet[52]=(byte)bad;
                bool rejected=false;try{Fs20CompatibilityMessage.Decode(packet);}catch(FormatException){rejected=true;}Check(rejected,"Invalid wire mask rejected");
            }
            Check(Fs20VariantPolicy.Enabled(9,"JP_FS20_A")&&Fs20VariantPolicy.Enabled(9,"JP_FS20_CTOL")&&!Fs20VariantPolicy.Enabled(9,"JP_FS20_T")&&!Fs20VariantPolicy.Enabled(9,"JP_FS20_AHS"),"Requested A/C-only profile");
            Console.WriteLine("VARIANT_POLICY_PASS checks="+checks+" subsets=128 acknowledgements=16384");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
