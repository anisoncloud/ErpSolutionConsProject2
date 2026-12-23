using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class RequisitionTests
    {
        private static readonly DateTime Today = new(2026, 12, 2);

        private static PurchaseRequisition Draft()
        {
            var pr = PurchaseRequisition.Create("PR-2026-0001", "Laptops", "IT", null, Today.AddDays(10), Today, "alice");
            pr.SetLines(new[] { new RequisitionLineInput(10, 5, null), new RequisitionLineInput(11, 2, "black") }, "alice");
            var n = 100;
            foreach (var l in pr.Lines) l.Id = ++n;
            return pr;
        }

        private static PurchaseRequisition Approved()
        {
            var pr = Draft();
            pr.Submit("alice", Today);
            pr.Approve("bob", false, Today);
            return pr;
        }

        [Fact]
        public void Header_and_lines_are_validated()
        {
            Assert.Throws<PiDomainException>(() => PurchaseRequisition.Create("PR-1", " ", null, null, Today, Today, null));
            Assert.Throws<PiDomainException>(() => PurchaseRequisition.Create("PR-1", "x", null, null, Today.AddDays(-1), Today, null));
            var pr = PurchaseRequisition.Create("PR-1", "x", null, null, Today, Today, null);
            Assert.Throws<PiDomainException>(() => pr.SetLines(Array.Empty<RequisitionLineInput>(), null));
            Assert.Throws<PiDomainException>(() => pr.SetLines(new[] { new RequisitionLineInput(1, 0, null) }, null));
            Assert.Throws<PiDomainException>(() => pr.SetLines(new[] { new RequisitionLineInput(1, 1, null), new RequisitionLineInput(1, 1, null) }, null));
        }

        [Fact]
        public void Cannot_submit_without_lines_and_submitted_cannot_be_edited()
        {
            var empty = PurchaseRequisition.Create("PR-1", "x", null, null, Today, Today, null);
            Assert.Throws<PiDomainException>(() => empty.Submit("a", Today));
            var pr = Draft();
            pr.Submit("alice", Today);
            Assert.Equal(RequisitionStatus.Submitted, pr.Status);
            Assert.Throws<PiDomainException>(() => pr.SetLines(new[] { new RequisitionLineInput(1, 1, null) }, null));
        }

        [Fact]
        public void The_requester_cannot_approve_their_own_requisition()
        {
            var pr = Draft();
            pr.Submit("alice", Today);
            Assert.Throws<PiDomainException>(() => pr.Approve("alice", false, Today));
            Assert.Throws<PiDomainException>(() => pr.Approve("ALICE", false, Today));
            pr.Approve("alice", true, Today);   // holds the self-approval permission
            Assert.Equal(RequisitionStatus.Approved, pr.Status);
        }

        [Fact]
        public void Another_person_can_approve()
        {
            var pr = Draft();
            pr.Submit("alice", Today);
            pr.Approve("bob", false, Today);
            Assert.Equal("bob", pr.ApprovedBy);
        }

        [Fact]
        public void Sending_back_returns_a_draft_with_the_reason_and_submit_clears_it()
        {
            var pr = Draft();
            pr.Submit("alice", Today);
            Assert.Throws<PiDomainException>(() => pr.Reject(" ", "bob"));
            pr.Reject("Quantity too high", "bob");
            Assert.Equal(RequisitionStatus.Draft, pr.Status);
            Assert.Equal("Quantity too high", pr.RejectionReason);
            pr.Submit("alice", Today);
            Assert.Null(pr.RejectionReason);
        }

        [Fact]
        public void Ordering_tracks_quantities_and_marks_the_requisition_ordered_when_complete()
        {
            var pr = Approved();
            var l1 = pr.Lines.First(); var l2 = pr.Lines.Last();
            pr.RegisterOrdered(l1.Id, 3);
            Assert.Equal(2, l1.RemainingQuantity);
            Assert.Equal(RequisitionStatus.Approved, pr.Status);
            Assert.Throws<PiDomainException>(() => pr.RegisterOrdered(l1.Id, 3));   // only 2 left
            pr.RegisterOrdered(l1.Id, 2);
            pr.RegisterOrdered(l2.Id, 2);
            Assert.Equal(RequisitionStatus.Ordered, pr.Status);
        }

        [Fact]
        public void Releasing_reopens_an_ordered_requisition()
        {
            var pr = Approved();
            foreach (var l in pr.Lines) pr.RegisterOrdered(l.Id, l.Quantity);
            Assert.Equal(RequisitionStatus.Ordered, pr.Status);
            pr.ReleaseOrdered(pr.Lines.First().Id, 1);
            Assert.Equal(RequisitionStatus.Approved, pr.Status);
            Assert.Throws<PiDomainException>(() => pr.ReleaseOrdered(pr.Lines.First().Id, 99));
        }

        [Fact]
        public void Only_an_approved_requisition_can_be_ordered()
        {
            var pr = Draft();
            Assert.Throws<PiDomainException>(() => pr.RegisterOrdered(pr.Lines.First().Id, 1));
        }

        [Fact]
        public void Cancel_needs_a_reason_and_is_blocked_while_orders_exist()
        {
            var pr = Approved();
            Assert.Throws<PiDomainException>(() => pr.Cancel(" ", null));
            pr.RegisterOrdered(pr.Lines.First().Id, 1);
            Assert.Throws<PiDomainException>(() => pr.Cancel("changed mind", null));
            pr.ReleaseOrdered(pr.Lines.First().Id, 1);
            pr.Cancel("changed mind", "alice");
            Assert.Equal(RequisitionStatus.Cancelled, pr.Status);
        }
    }

    public class PurchaseOrderTests
    {
        private static readonly DateTime Today = new(2026, 12, 2);

        private static PurchaseOrder Draft()
        {
            var po = PurchaseOrder.Create("PO-2026-0001", 7, Today.AddDays(5), 30, null, null, Today, "alice");
            po.SetLines(new[] { new OrderLineInput(10, 5, 10m), new OrderLineInput(11, 2, 25.5m) }, "alice");
            var n = 100;
            foreach (var l in po.Lines) l.Id = ++n;
            return po;
        }

        private static PurchaseOrder Approved(bool sent = false)
        {
            var po = Draft();
            po.Submit("alice", Today);
            po.Approve("bob", false, Today);
            if (sent) po.MarkSent(Today, "alice");
            return po;
        }

        [Fact]
        public void Total_is_the_sum_of_rounded_line_totals()
        {
            var po = Draft();
            Assert.Equal(5 * 10m + 2 * 25.5m, po.Total);
        }

        [Fact]
        public void Header_and_lines_are_validated()
        {
            Assert.Throws<PiDomainException>(() => PurchaseOrder.Create("PO-1", 0, Today, 0, null, null, Today, null));
            Assert.Throws<PiDomainException>(() => PurchaseOrder.Create("PO-1", 1, Today.AddDays(-1), 0, null, null, Today, null));
            Assert.Throws<PiDomainException>(() => PurchaseOrder.Create("PO-1", 1, Today, 400, null, null, Today, null));
            var po = PurchaseOrder.Create("PO-1", 1, Today, 0, null, null, Today, null);
            Assert.Throws<PiDomainException>(() => po.SetLines(new[] { new OrderLineInput(1, 1, 0) }, null));
            Assert.Throws<PiDomainException>(() => po.SetLines(new[] { new OrderLineInput(1, 0, 5) }, null));
            Assert.Throws<PiDomainException>(() => po.SetLines(new[] { new OrderLineInput(1, 1, 5), new OrderLineInput(1, 1, 5) }, null));
        }

        [Fact]
        public void Order_date_can_be_earlier_but_not_in_the_future()
        {
            var past = Today.AddDays(-20);
            Assert.Equal(Today, Draft().OrderDate);
            var po = PurchaseOrder.Create("PO-1", 1, past.AddDays(3), 0, null, null, Today, null, orderDate: past);
            Assert.Equal((past, past.AddDays(3)), (po.OrderDate, po.ExpectedDate));
            Assert.Throws<PiDomainException>(() => po.SetHeader(1, Today.AddDays(5), 0, null, null, Today, null, orderDate: Today.AddDays(1)));
            Assert.Throws<PiDomainException>(() => po.SetHeader(1, past.AddDays(-1), 0, null, null, Today, null));
            Assert.Equal(past, po.OrderDate);
            po.SetHeader(1, Today, 0, null, null, Today, null, orderDate: Today.AddDays(-1));
            Assert.Equal(Today.AddDays(-1), po.OrderDate);
        }

        [Fact]
        public void Preparer_cannot_approve_but_another_person_can()
        {
            var po = Draft();
            po.Submit("alice", Today);
            Assert.Throws<PiDomainException>(() => po.Approve("alice", false, Today));
            po.Approve("bob", false, Today);
            Assert.Equal(PurchaseOrderStatus.Approved, po.Status);
        }

        [Fact]
        public void Rejected_order_returns_to_draft_and_can_be_changed()
        {
            var po = Draft();
            po.Submit("alice", Today);
            po.Reject("Price too high", "bob");
            Assert.Equal(PurchaseOrderStatus.Draft, po.Status);
            po.SetLines(new[] { new OrderLineInput(10, 5, 9m) }, "alice");
            Assert.Equal(45m, po.Total);
        }

        [Fact]
        public void Approved_order_is_locked_until_it_is_sent()
        {
            var po = Approved();
            Assert.Throws<PiDomainException>(() => po.SetLines(new[] { new OrderLineInput(1, 1, 1) }, null));
            po.MarkSent(Today, "alice");
            Assert.Equal(PurchaseOrderStatus.Sent, po.Status);
            Assert.Throws<PiDomainException>(() => po.MarkSent(Today, "alice"));
        }

        [Fact]
        public void Receipts_move_the_order_through_partial_to_received()
        {
            var po = Approved(sent: true);
            var l1 = po.Lines.First(); var l2 = po.Lines.Last();
            po.RegisterReceipt(l1.Id, 3);
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived, po.Status);
            Assert.Equal(2, l1.OpenQuantity);
            Assert.Throws<PiDomainException>(() => po.RegisterReceipt(l1.Id, 3));
            po.RegisterReceipt(l1.Id, 2);
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived, po.Status);
            po.RegisterReceipt(l2.Id, 2);
            Assert.Equal(PurchaseOrderStatus.Received, po.Status);
            Assert.Throws<PiDomainException>(() => po.RegisterReceipt(l2.Id, 1));
        }

        [Fact]
        public void Reversing_a_receipt_steps_the_status_back()
        {
            var po = Approved(sent: true);
            foreach (var l in po.Lines) po.RegisterReceipt(l.Id, l.Quantity);
            Assert.Equal(PurchaseOrderStatus.Received, po.Status);
            po.ReverseReceipt(po.Lines.First().Id, 5);
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived, po.Status);
            po.ReverseReceipt(po.Lines.Last().Id, 2);
            Assert.Equal(PurchaseOrderStatus.Sent, po.Status);
            Assert.Throws<PiDomainException>(() => po.ReverseReceipt(po.Lines.First().Id, 1));
        }

        [Fact]
        public void A_draft_order_cannot_receive_goods()
        {
            var po = Draft();
            Assert.Throws<PiDomainException>(() => po.RegisterReceipt(po.Lines.First().Id, 1));
        }

        [Fact]
        public void Overdue_only_applies_to_orders_still_open_for_receiving()
        {
            var po = Approved(sent: true);
            Assert.False(po.IsOverdue(Today));
            Assert.True(po.IsOverdue(Today.AddDays(6)));
            foreach (var l in po.Lines) po.RegisterReceipt(l.Id, l.Quantity);
            Assert.False(po.IsOverdue(Today.AddDays(30)));
        }

        [Fact]
        public void Cancel_needs_a_reason_and_is_blocked_after_receiving()
        {
            var po = Approved(sent: true);
            Assert.Throws<PiDomainException>(() => po.Cancel(" ", null));
            po.RegisterReceipt(po.Lines.First().Id, 1);
            Assert.Throws<PiDomainException>(() => po.Cancel("changed mind", null));
            var other = Approved();
            other.Cancel("changed mind", "alice");
            Assert.Equal(PurchaseOrderStatus.Cancelled, other.Status);
        }

        [Fact]
        public void Close_short_only_for_a_partly_received_order()
        {
            var po = Approved(sent: true);
            Assert.Throws<PiDomainException>(() => po.Close("supplier stopped", null));
            po.RegisterReceipt(po.Lines.First().Id, 1);
            Assert.Throws<PiDomainException>(() => po.Close(" ", null));
            po.Close("supplier stopped production", "alice");
            Assert.Equal(PurchaseOrderStatus.Closed, po.Status);
            Assert.False(po.IsOpenForReceiving);
        }

        [Fact]
        public void Link_to_the_source_is_kept()
        {
            var po = PurchaseOrder.Create("PO-1", 1, Today, 0, null, null, Today, null, requisitionId: 4, rfqId: 5, quotationId: 6);
            Assert.Equal((4, 5, 6), (po.RequisitionId, po.RfqId, po.QuotationId));
        }
    }
}
