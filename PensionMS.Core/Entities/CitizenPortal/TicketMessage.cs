using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.CitizenPortal;

/// <summary>
/// رسائل التذاكر (TicketMessage)
/// </summary>
public class TicketMessage : AuditableEntity
{
    public int TicketMessageID { get; set; }
    
    public int TicketID { get; set; }
    public virtual SupportTicket Ticket { get; set; } = null!;
    
    public string SenderType { get; set; } = string.Empty;  // CITIZEN | STAFF
    public int? SenderUserID { get; set; }                   // null if citizen
    public string Content { get; set; } = string.Empty;
    


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }
    public virtual User? DeletedByUser { get; set; }

    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}