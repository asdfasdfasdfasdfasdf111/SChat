// SChat.Core — QR/扫码结果（保留 DeltaChat QrInfo 的形状，页面代码不用改）。
using System;

namespace SChat.Core.Sync
{
    public sealed class QrInfo
    {
        public const int AskVerifyContact = 200;
        public const int AskVerifyGroup = 202;
        public const int FprOk = 210;
        public const int FprMismatch = 220;
        public const int FprWithoutAddr = 230;
        public const int Account = 250;
        public const int Addr = 320;
        public const int Text = 330;
        public const int Url = 332;
        public const int Error = 400;
        public const int Login = 520;
        public const int Backup = 251;

        public int State;
        public uint ContactId;
        public string Text1 = "";
        public string Fingerprint = "";
        public string Address = "";
        public string Name = "";
        public string InviteNumber = "";
        public string Auth = "";
        public string GrpId = "";
        public string GrpName = "";
    }
}
