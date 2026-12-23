using RoutinIsland;
using System;
using System.Windows;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
class Check {
    sealed class Fake : HttpMessageHandler {
        public int Code;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken t){
            Assert(r.RequestUri.AbsoluteUri=="https://api.routin.ai/plan/v1/usage" && r.Method==HttpMethod.Get);
            if(Code==0) throw new HttpRequestException();
            return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)Code));
        }
    }
    static void Assert(bool b) { if (!b) throw new Exception("Check failed"); }
    [STAThread]
    static int Main(string[] args){
        try {
            if(args.Length==1 && args[0]=="--live") {
                var item=Routin.Query(Local.Read()).GetAwaiter().GetResult();
                if (item==null) Console.WriteLine("No active subscription.");
                else {
                    Console.WriteLine("Active subscription: "+item.planName);
                    if(item.Tokens) Console.WriteLine("Tokens: {0} used, {1} left",item.consumedTokens,item.remainingTokens);
                    else {
                        Console.WriteLine("Weekly: {0} used, {1} left, {2} total. {3}",Usage.Amount(item.weeklyUsedUsd),Usage.Amount(item.weeklyRemainingUsd),Usage.Amount(item.weeklyLimitUsd),Usage.Reset(item.weekWindowEndAt));
                        Console.WriteLine("Monthly: {0} used, {1} left, {2} total. {3}",Usage.Amount(item.monthlyUsedUsd),item.Unlimited?"unlimited":Usage.Amount(item.monthlyRemainingUsd),Usage.Amount(item.monthlyLimitUsd),Usage.Reset(item.monthWindowEndAt));
                    }
                }
                return 0;
            }
            const string sample = @"{""planName"":""Pro"",""weeklyLimitUsd"":50,""monthlyLimitUsd"":200,
                ""weeklyUsedUsd"":8.6,""weeklyRemainingUsd"":41.4,""monthlyUsedUsd"":32.4,""monthlyRemainingUsd"":167.6,
                ""weekWindowEndAt"":""2026-05-15T00:00:00Z"",""monthWindowEndAt"":""2026-06-05T00:00:00Z""}";
            Usage pro=Usage.Parse(sample);
            Assert(Usage.Amount(pro.weeklyRemainingUsd)=="$41.40" && Usage.Amount(pro.monthlyUsedUsd)=="$32.40");
            Assert(Usage.Parse("null")==null && Usage.Fraction(-1,50)==0 && Usage.Fraction(51,50)==1);
            Assert(!Routin.Valid("ak-12345")&&!Routin.Valid("plan-")&&!Routin.Valid("plan-ab\ncd")&&Routin.Valid("plan-abc"));
            try { Usage.Parse(@"{""planName"":""Unknown""}"); throw new Exception(); } catch(FormatException) {}
            var unlimited=Usage.Parse(sample.Replace(":200",":0").Replace(":41.4",":0").Replace(":8.6",":50"));
            Assert(unlimited.Unlimited && !pro.Unlimited);
            var tokens=Usage.Parse(@"{""planName"":""Tokens"",""totalTokens"":1500000,""consumedTokens"":750000,""remainingTokens"":750000}");
            Assert(tokens.Tokens);
            var app = new Application();
            var fake=new Fake();
            Routin.Client=new HttpClient(fake);
            foreach(int code in new[]{0,401,403,429,502}) {
                fake.Code=code;
                try{Routin.Query("plan-test").GetAwaiter().GetResult(); throw new Exception("Invalid response accepted");}
                catch(QueryError err){
                    Assert(err.Invalid==(code==401||code==403) && err.Limited==(code==429));
                    if(code==0) Assert(err.Message.Contains("网络"));
                }
            }
            var island=new Island(null,true);
            if(args.Length==2 && args[0]=="--quotas") {
                Directory.CreateDirectory(args[1]);
                foreach (int percent in new[]{83,54,30,20,10,4,0,100}) {
                    pro.weeklyRemainingUsd=percent*pro.weeklyLimitUsd/100m;
                    pro.weeklyUsedUsd=pro.weeklyLimitUsd-pro.weeklyRemainingUsd;
                    island.Capture(Path.Combine(args[1],percent+".png"),pro,true,true);
                }
                return 0;
            }
            if(args.Length==2 && args[0]=="--frames") {
                var preview=new Spring();
                preview.Reset(0);
                pro.planName="示例套餐";
                for(int i=0;i<=75;i++) {
                    if(i>0) preview.Advance(i>40,.02);
                    island.Capture(Path.Combine(args[1],i.ToString("D3")+".png"),pro,false,true,preview.Position);
                }
                return 0;
            }
            island.Capture("tests/setup.png");
            island.Capture("tests/preview.png",pro);
            island.Capture("tests/mini.png",pro,true);
            island.Capture("tests/unlimited.png",unlimited);
            island.Capture("tests/empty-week.png",unlimited,true,true);
            island.Capture("tests/tokens.png",tokens);
            Assert(Island.AtTop(0,0) && Island.AtTop(-975,-1000) && !Island.AtTop(33,0));
            pro.planName="成长版";
            island.Capture("tests/dock.png",pro,true,true);
            island.Capture("tests/detail.png",pro,false,true);
            var spring=new Spring();
            spring.Reset(0);
            double peak=0;
            for(int i=1;i<=80;i++) {
                spring.Advance(false,1.0/100);
                peak=Math.Max(peak,spring.Position);
                if (i==5||i==9||i==12||i==17||i==29)
                    island.Capture("tests/wave"+i+".png",pro,false,true,spring.Position);
            }
            Assert(peak>1.03 && peak<1.055 && spring.Position==1);
            // Check the visible contour across the full travel including overshoot.
            foreach(var scale in new[]{1.0,1.25,1.5,2.0}) for(int step=0;step<=106;step++){
                double t=step/100.0;
                double h=Math.Round((48+229*t)*scale)/scale;
                var fig=Island.Outline(354,h,t).GetFlattenedPathGeometry(.05,
                    System.Windows.Media.ToleranceType.Absolute).Figures[0];
                var prev=fig.StartPoint;
                bool flatBottom=false;
                foreach(var segment in fig.Segments) {
                    var points=segment is System.Windows.Media.LineSegment line ?
                        new System.Windows.Media.PointCollection {line.Point} :
                        ((System.Windows.Media.PolyLineSegment)segment).Points;
                    foreach(var pt in points) {
                        if (pt==fig.StartPoint && prev.X>229) continue;
                        if (prev.X<=159 && pt.X>=299 && Math.Abs(prev.Y-h)<.001 && Math.Abs(pt.Y-h)<.001)
                            flatBottom=true;
                        if(pt.X<prev.X-.001 || (pt.X<=229 ? pt.Y<prev.Y-.001 : pt.Y>prev.Y+.001))
                            throw new Exception($"Contour at {t} {scale}: {prev} -> {pt}, start {fig.StartPoint}");
                        prev=pt;
                    }
                }
                if (!flatBottom) throw new Exception($"Bottom edge is not level at {t}, scale {scale}");
            }
            Console.WriteLine("OK: 428 edge profiles, flat bottom, no indentation or backtracking");
            for(int hz=30;hz<=240;hz+=30) {
                spring.Reset(0);
                for(int i=0;i<hz*2;i++){
                    bool close=(i>=hz/5 && i<hz/3) || i>=hz;
                    double before=spring.Position;
                    spring.Advance(close,1.0/hz);
                    Assert(spring.Position>=0 && spring.Position<1.07);
                    Assert(Math.Abs(spring.Position-before)<11.0/hz);
                    if(i==hz-1)Assert(spring.Position==1);
                }
                Assert(spring.Position==0);
            }
            Console.WriteLine("OK: spring, reversal, settlement at 30-240 Hz");
            island.TestTextPositions(pro);
            if(Array.IndexOf(args,"--offline")<0) island.TestTransition(pro);
            Console.WriteLine("OK: contracts, quotas, key format, rendering");
            return 0;
        } catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
    }
}
