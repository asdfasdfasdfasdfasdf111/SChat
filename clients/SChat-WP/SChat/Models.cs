namespace SChat;

public record Conv(int Id, string Kind, string Title, string PeerName, string PeerAvatar,
                   string LastText, string LastAt, string OwnerId, string Bg) {
    public bool IsGroup => Kind == "group";
    public string Display => IsGroup ? (Title.Length > 0 ? Title : "群聊") : (PeerName.Length > 0 ? PeerName : "会话");
}

public record Msg(long Id, int ConvId, int UserId, string Username, string Kind,
                  string Text, string FileName, long FileSize, string FilePath, string CreatedAt,
                  long QuoteId = 0, string QuoteText = "", string QuoteWho = "") {
    public bool Mine => UserId == Api.MyId;
    public string Time => CreatedAt.Length >= 16 ? CreatedAt.Substring(11, 5) : "";
    public string Day => CreatedAt.Length >= 10 ? CreatedAt.Substring(0, 10) : "";
}

public record Friend(int Id, string Username, string Avatar) { public string Number => "#" + Id; }

public record FriendRequest(int Id, int FromId, string Username, string Note) { }

public record Post(int Id, int UserId, string Username, string Avatar, string Text,
                   string ImagePath, string CreatedAt, int Likes, bool Liked) {
    public string Time => CreatedAt.Length >= 16 ? CreatedAt.Substring(0, 16) : CreatedAt;
}
