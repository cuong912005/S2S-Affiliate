using System.Text.Json.Serialization;

namespace S2S.SharedKernel.Enums;

// Truyền enum bằng tên để client hiểu trạng thái mà không phụ thuộc thứ tự khai báo số.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CampaignParticipationMode { Open = 0, ApprovalRequired = 1 }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CampaignApplicationStatus { Pending = 0, Approved = 1, Rejected = 2, Withdrawn = 3 }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CampaignMembershipStatus { Active = 0, Suspended = 1, Left = 2 }
