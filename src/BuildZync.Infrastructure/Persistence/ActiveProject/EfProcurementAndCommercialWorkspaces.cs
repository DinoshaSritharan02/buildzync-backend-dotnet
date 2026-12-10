using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Shared;
using Microsoft.EntityFrameworkCore;

using DbAgreement = BuildZync.Domain.Modules.Tender.Agreement;
using DbClaimLineItem = BuildZync.Domain.Modules.Commercial.ClaimLineItem;
using DbContractAdjustmentEntry = BuildZync.Domain.Modules.Commercial.ContractAdjustmentEntry;
using DbExternalPaymentEvent = BuildZync.Domain.Modules.Commercial.ExternalPaymentEvent;
using DbExternalPaymentRecord = BuildZync.Domain.Modules.Commercial.ExternalPaymentRecord;
using DbFileAsset = BuildZync.Domain.Modules.Administration.FileAsset;
using DbMilestone = BuildZync.Domain.Modules.Execution.Milestone;
using DbMilestoneClaim = BuildZync.Domain.Modules.Commercial.MilestoneClaim;
using DbPaymentAllocation = BuildZync.Domain.Modules.Commercial.PaymentAllocation;
using DbProjectTask = BuildZync.Domain.Modules.Execution.ProjectTask;
using DbVariationLineItem = BuildZync.Domain.Modules.Commercial.VariationLineItem;
using DbVariationRequest = BuildZync.Domain.Modules.Commercial.VariationRequest;

namespace BuildZync.Infrastructure.Persistence.ActiveProject;

public sealed class EfProcurementWorkspace(BuildZyncDbContext db) : IProcurementWorkspace
{
    public async Task<IReadOnlyList<MaterialRequestBehavior>> ListRequestsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<MaterialRequest>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapRequest).ToList();
    }

    public async Task<MaterialRequestBehavior?> GetRequestAsync(
        Guid projectId,
        Guid materialRequestId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(materialRequestId, "mr");
        var row = await db.Set<MaterialRequest>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && candidates.Contains(r.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<MaterialRequest>().AsNoTracking()
                .Where(r => r.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(r => DbIdCodec.ToGuid(r.Id) == materialRequestId);

        return row is null ? null : MapRequest(row);
    }

    public void SaveRequest(MaterialRequestBehavior request)
    {
        ArgumentNullException.ThrowIfNull(request);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, request.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(request.ProjectId);
            var taskCandidates = DbIdCodec.CandidateIds(request.TaskId, "tsk");
            var taskId = db.Set<DbProjectTask>().Where(t => taskCandidates.Contains(t.Id)).Select(t => t.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(request.TaskId);
            var reqUserId = DbIdCodec.ResolveUserIdAsync(db, request.RequestedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(request.RequestedByUserId);
            var pmUserId = request.ReviewedByPmUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, request.ReviewedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(request.Id, "mr");
            var existing = db.Set<MaterialRequest>().FirstOrDefault(r => candidates.Contains(r.Id));
            if (existing is not null)
            {
                existing.MaterialName = request.MaterialName;
                existing.Specification = request.Specification;
                existing.Unit = request.Unit;
                existing.RequestedQty = request.RequestedQty;
                existing.NeedByDate = request.NeedByDate;
                existing.Status = request.Status.ToString();
                existing.ReviewedByPmUserId = pmUserId;
                existing.SelectedOptionName = request.RejectionReason;
                return;
            }

            db.Set<MaterialRequest>().Add(new MaterialRequest
            {
                Id = DbIdCodec.ToDbId(request.Id),
                ProjectId = projectId,
                TaskId = taskId,
                RequestedByUserId = reqUserId,
                MaterialName = request.MaterialName,
                Specification = request.Specification,
                Unit = request.Unit,
                RequestedQty = request.RequestedQty,
                NeedByDate = request.NeedByDate,
                Status = request.Status.ToString(),
                CreatedAt = request.CreatedAt,
                ReviewedByPmUserId = pmUserId,
                SelectedOptionName = request.RejectionReason
            });
        });
    }

    public async Task<IReadOnlyList<ExternalVendorBehavior>> ListVendorsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return [];
        }

        var rows = await db.Set<ExternalVendor>().AsNoTracking()
            .Where(v => v.OrgId == dbOrgId)
            .OrderBy(v => v.VendorName)
            .ToListAsync(cancellationToken);

        return rows.Select(MapVendor).ToList();
    }

    public async Task<ExternalVendorBehavior?> GetVendorAsync(
        Guid vendorId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(vendorId, "vnd");
        var row = await db.Set<ExternalVendor>().AsNoTracking()
            .Where(v => candidates.Contains(v.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<ExternalVendor>().AsNoTracking().ToListAsync(cancellationToken))
                .FirstOrDefault(v => DbIdCodec.ToGuid(v.Id) == vendorId);

        return row is null ? null : MapVendor(row);
    }

    public void SaveVendor(ExternalVendorBehavior vendor)
    {
        ArgumentNullException.ThrowIfNull(vendor);

        EfWriteHelper.CommitSync(db, () =>
        {
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, vendor.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(vendor.OrganisationId);

            var candidates = DbIdCodec.CandidateIds(vendor.Id, "vnd");
            var existing = db.Set<ExternalVendor>().FirstOrDefault(v => candidates.Contains(v.Id));
            if (existing is not null)
            {
                existing.VendorName = vendor.VendorName;
                existing.ContactPerson = vendor.ContactPerson;
                existing.Phone = vendor.Phone;
                existing.Email = vendor.Email;
                existing.Category = vendor.Category;
                existing.IsActive = vendor.IsActive;
                return;
            }

            db.Set<ExternalVendor>().Add(new ExternalVendor
            {
                Id = DbIdCodec.ToDbId(vendor.Id),
                OrgId = orgId,
                VendorName = vendor.VendorName,
                ContactPerson = vendor.ContactPerson,
                Phone = vendor.Phone,
                Email = vendor.Email,
                Address = "Sri Lanka",
                Category = vendor.Category,
                IsActive = vendor.IsActive,
                CreatedAt = DateTimeOffset.UtcNow
            });
        });
    }

    public async Task<IReadOnlyList<ExternalPurchaseOrderBehavior>> ListPurchaseOrdersAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<ExternalPurchaseOrder>().AsNoTracking()
            .Where(p => p.ProjectId == dbProjectId)
            .OrderByDescending(p => p.IssuedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapPo).ToList();
    }

    public async Task<ExternalPurchaseOrderBehavior?> GetPurchaseOrderAsync(
        Guid projectId,
        Guid purchaseOrderId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(purchaseOrderId, "po");
        var row = await db.Set<ExternalPurchaseOrder>().AsNoTracking()
            .Where(p => p.ProjectId == dbProjectId && candidates.Contains(p.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<ExternalPurchaseOrder>().AsNoTracking()
                .Where(p => p.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(p => DbIdCodec.ToGuid(p.Id) == purchaseOrderId);

        return row is null ? null : MapPo(row);
    }

    public async Task<IReadOnlyList<PurchaseOrderLineBehavior>> ListPoLinesAsync(
        Guid purchaseOrderId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(purchaseOrderId, "po");
        var poId = await db.Set<ExternalPurchaseOrder>().AsNoTracking()
            .Where(p => candidates.Contains(p.Id))
            .Select(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? DbIdCodec.ToDbId(purchaseOrderId);

        var rows = await db.Set<PurchaseOrderLine>().AsNoTracking()
            .Where(l => l.PurchaseOrderId == poId)
            .OrderBy(l => l.ItemCode)
            .ToListAsync(cancellationToken);

        return rows.Select(l => new PurchaseOrderLineBehavior(
            Id: DbIdCodec.ToGuid(l.Id),
            PurchaseOrderId: DbIdCodec.ToGuid(l.PurchaseOrderId),
            ItemCode: l.ItemCode,
            ItemDescription: l.ItemDescription,
            Unit: l.Unit,
            OrderedQty: l.OrderedQty)).ToList();
    }

    public void SavePurchaseOrder(
        ExternalPurchaseOrderBehavior po,
        IReadOnlyList<PurchaseOrderLineBehavior> lines,
        MaterialRequestBehavior linkedRequest)
    {
        ArgumentNullException.ThrowIfNull(po);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(linkedRequest);

        SaveRequest(linkedRequest);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, po.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(po.ProjectId);
            var orgId = DbIdCodec.ResolveOrgIdAsync(db, po.OrganisationId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(po.OrganisationId);
            var vendorCandidates = DbIdCodec.CandidateIds(po.VendorId, "vnd");
            var vendorId = db.Set<ExternalVendor>().Where(v => vendorCandidates.Contains(v.Id)).Select(v => v.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(po.VendorId);
            var mrCandidates = DbIdCodec.CandidateIds(po.MaterialRequestId, "mr");
            var mrId = db.Set<MaterialRequest>().Where(m => mrCandidates.Contains(m.Id)).Select(m => m.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(po.MaterialRequestId);
            var issuedBy = DbIdCodec.ResolveUserIdAsync(db, po.IssuedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(po.IssuedByUserId);

            var poCandidates = DbIdCodec.CandidateIds(po.Id, "po");
            var existing = db.Set<ExternalPurchaseOrder>().FirstOrDefault(p => poCandidates.Contains(p.Id));
            var dbPoId = existing?.Id ?? DbIdCodec.ToDbId(po.Id);

            if (existing is not null)
            {
                existing.Status = po.Status.ToString();
                existing.TotalAmountMinorUnits = po.TotalAmountMinorUnits;
                existing.ExpectedDeliveryDate = po.ExpectedDeliveryDate;
                existing.RowVersion = po.RowVersion;
                existing.Items = EfJson.Serialize(lines);
            }
            else
            {
                db.Set<ExternalPurchaseOrder>().Add(new ExternalPurchaseOrder
                {
                    Id = dbPoId,
                    ProjectId = projectId,
                    OrgId = orgId,
                    VendorId = vendorId,
                    PoNumber = po.PoNumber,
                    MaterialRequestId = mrId,
                    Items = EfJson.Serialize(lines),
                    TotalAmountMinorUnits = po.TotalAmountMinorUnits,
                    Currency = "LKR",
                    Status = po.Status.ToString(),
                    ExpectedDeliveryDate = po.ExpectedDeliveryDate,
                    IssuedByUserId = issuedBy,
                    IssuedAt = po.IssuedAt,
                    CreatedAt = po.IssuedAt,
                    RowVersion = po.RowVersion
                });
            }

            foreach (var line in lines)
            {
                var lineId = DbIdCodec.ToDbId(line.Id);
                if (!db.Set<PurchaseOrderLine>().Any(l => l.Id == lineId))
                {
                    db.Set<PurchaseOrderLine>().Add(new PurchaseOrderLine
                    {
                        Id = lineId,
                        PurchaseOrderId = dbPoId,
                        MaterialRequestId = mrId,
                        ItemCode = line.ItemCode,
                        ItemDescription = line.ItemDescription,
                        Unit = line.Unit,
                        OrderedQty = line.OrderedQty,
                        UnitRateMinorUnits = 0m,
                        LineAmountMinorUnits = 0L,
                        CreatedAt = po.IssuedAt
                    });
                }
            }
        });
    }

    public async Task<IReadOnlyList<MaterialReceiptBehavior>> ListReceiptsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var receipts = await db.Set<MaterialReceipt>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var receiptIds = receipts.Select(r => r.Id).ToList();
        var linesByReceipt = (await db.Set<MaterialReceiptLine>().AsNoTracking()
            .Where(l => receiptIds.Contains(l.ReceiptId))
            .ToListAsync(cancellationToken))
            .GroupBy(l => l.ReceiptId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return receipts.Select(r =>
        {
            linesByReceipt.TryGetValue(r.Id, out var lines);
            return MapReceipt(r, lines ?? []);
        }).ToList();
    }

    public async Task<MaterialReceiptBehavior?> GetReceiptAsync(
        Guid projectId,
        Guid receiptId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(receiptId, "grn");
        var row = await db.Set<MaterialReceipt>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && candidates.Contains(r.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<MaterialReceipt>().AsNoTracking()
                .Where(r => r.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(r => DbIdCodec.ToGuid(r.Id) == receiptId);

        if (row is null)
        {
            return null;
        }

        var lines = await db.Set<MaterialReceiptLine>().AsNoTracking()
            .Where(l => l.ReceiptId == row.Id)
            .ToListAsync(cancellationToken);

        return MapReceipt(row, lines);
    }

    public void SaveReceipt(
        MaterialReceiptBehavior receipt,
        ExternalPurchaseOrderBehavior? updatedPo = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, receipt.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(receipt.ProjectId);
            var poCandidates = DbIdCodec.CandidateIds(receipt.PurchaseOrderId, "po");
            var po = db.Set<ExternalPurchaseOrder>().FirstOrDefault(p => poCandidates.Contains(p.Id));
            var dbPoId = po?.Id ?? DbIdCodec.ToDbId(receipt.PurchaseOrderId);
            if (po is not null && updatedPo is not null)
            {
                po.Status = updatedPo.Status.ToString();
                po.RowVersion = updatedPo.RowVersion;
            }

            var gkId = DbIdCodec.ResolveUserIdAsync(db, receipt.GateKeeperSupervisorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(receipt.GateKeeperSupervisorUserId);

            var candidates = DbIdCodec.CandidateIds(receipt.Id, "grn");
            var existing = db.Set<MaterialReceipt>().FirstOrDefault(r => candidates.Contains(r.Id));
            var dbReceiptId = existing?.Id ?? DbIdCodec.ToDbId(receipt.Id);

            if (existing is not null)
            {
                existing.ReviewStatus = receipt.ReviewStatus.ToString();
                existing.PublishedToOwner = receipt.PublishedToOwner;
                existing.DiscrepanciesNote = receipt.DiscrepanciesNote;
                existing.ConditionStatus = receipt.ConditionStatus.ToString();
            }
            else
            {
                db.Set<MaterialReceipt>().Add(new MaterialReceipt
                {
                    Id = dbReceiptId,
                    PoId = dbPoId,
                    ProjectId = projectId,
                    GateKeeperUserId = gkId,
                    GrnNumber = receipt.GrnNumber,
                    ReceivedDate = receipt.ReceivedDate,
                    DeliveryNoteNo = receipt.DeliveryNoteNo,
                    VehicleNo = receipt.VehicleNo,
                    ItemsReceived = EfJson.Serialize(receipt.Lines),
                    ConditionStatus = receipt.ConditionStatus.ToString(),
                    DeliverySlipPhotoUrl = "pending-upload",
                    DiscrepanciesNote = receipt.DiscrepanciesNote,
                    CreatedAt = receipt.CreatedAt,
                    ReviewStatus = receipt.ReviewStatus.ToString(),
                    PublishedToOwner = receipt.PublishedToOwner
                });
            }

            foreach (var line in receipt.Lines)
            {
                var lineId = DbIdCodec.ToDbId(line.Id);
                if (!db.Set<MaterialReceiptLine>().Any(l => l.Id == lineId))
                {
                    var poLineCandidates = DbIdCodec.CandidateIds(line.PurchaseOrderLineId, "pol");
                    var poLineId = db.Set<PurchaseOrderLine>()
                        .Where(pl => poLineCandidates.Contains(pl.Id))
                        .Select(pl => pl.Id)
                        .FirstOrDefault() ?? DbIdCodec.ToDbId(line.PurchaseOrderLineId);

                    db.Set<MaterialReceiptLine>().Add(new MaterialReceiptLine
                    {
                        Id = lineId,
                        ReceiptId = dbReceiptId,
                        PurchaseOrderLineId = poLineId,
                        ArrivedQty = line.ArrivedQty,
                        AcceptedQty = line.AcceptedQty,
                        RejectedQty = line.RejectedQty,
                        DamagedQty = line.DamagedQty,
                        Notes = line.Notes,
                        CreatedAt = receipt.CreatedAt
                    });
                }
            }
        });
    }

    private static MaterialRequestBehavior MapRequest(MaterialRequest row)
    {
        var status = Enum.TryParse<MaterialRequestStatus>(row.Status, ignoreCase: true, out var parsed)
            ? parsed
            : default;
        return new MaterialRequestBehavior(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            TaskId: DbIdCodec.ToGuid(row.TaskId),
            RequestedByUserId: DbIdCodec.ToGuid(row.RequestedByUserId),
            MaterialName: row.MaterialName,
            Specification: row.Specification,
            Unit: row.Unit,
            RequestedQty: row.RequestedQty,
            NeedByDate: row.NeedByDate,
            Status: status,
            CreatedAt: row.CreatedAt,
            ReviewedByPmUserId: string.IsNullOrWhiteSpace(row.ReviewedByPmUserId)
                ? null
                : DbIdCodec.ToGuid(row.ReviewedByPmUserId),
            RejectionReason: row.SelectedOptionName);
    }

    private static ExternalVendorBehavior MapVendor(ExternalVendor row) => new(
        Id: DbIdCodec.ToGuid(row.Id),
        OrganisationId: DbIdCodec.ToGuid(row.OrgId),
        VendorName: row.VendorName,
        ContactPerson: row.ContactPerson,
        Phone: row.Phone,
        Category: row.Category,
        IsActive: row.IsActive,
        Email: row.Email);

    private static ExternalPurchaseOrderBehavior MapPo(ExternalPurchaseOrder row)
    {
        var status = Enum.TryParse<PurchaseOrderStatus>(row.Status, ignoreCase: true, out var parsed)
            ? parsed
            : default;
        return new ExternalPurchaseOrderBehavior(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            OrganisationId: DbIdCodec.ToGuid(row.OrgId),
            VendorId: DbIdCodec.ToGuid(row.VendorId),
            PoNumber: row.PoNumber,
            MaterialRequestId: DbIdCodec.ToGuid(row.MaterialRequestId),
            TotalAmountMinorUnits: row.TotalAmountMinorUnits,
            Status: status,
            ExpectedDeliveryDate: row.ExpectedDeliveryDate,
            IssuedByUserId: DbIdCodec.ToGuid(row.IssuedByUserId),
            IssuedAt: row.IssuedAt,
            RowVersion: row.RowVersion);
    }

    private static MaterialReceiptBehavior MapReceipt(
        MaterialReceipt row,
        IReadOnlyList<MaterialReceiptLine> lines)
    {
        var condition = Enum.TryParse<ReceiptConditionStatus>(row.ConditionStatus, ignoreCase: true, out var c)
            ? c
            : default;
        var review = Enum.TryParse<GrnReviewStatus>(row.ReviewStatus, ignoreCase: true, out var rev)
            ? rev
            : GrnReviewStatus.Submitted;

        return new MaterialReceiptBehavior(
            Id: DbIdCodec.ToGuid(row.Id),
            PurchaseOrderId: DbIdCodec.ToGuid(row.PoId),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            GateKeeperSupervisorUserId: DbIdCodec.ToGuid(row.GateKeeperUserId),
            GrnNumber: row.GrnNumber,
            ReceivedDate: row.ReceivedDate,
            DeliveryNoteNo: row.DeliveryNoteNo,
            VehicleNo: row.VehicleNo,
            ConditionStatus: condition,
            ReviewStatus: review,
            CreatedAt: row.CreatedAt,
            Lines: lines.Select(l => new MaterialReceiptLineBehavior(
                Id: DbIdCodec.ToGuid(l.Id),
                PurchaseOrderLineId: DbIdCodec.ToGuid(l.PurchaseOrderLineId),
                ArrivedQty: l.ArrivedQty,
                AcceptedQty: l.AcceptedQty,
                RejectedQty: l.RejectedQty,
                DamagedQty: l.DamagedQty,
                Notes: l.Notes)).ToList(),
            DiscrepanciesNote: row.DiscrepanciesNote,
            PublishedToOwner: row.PublishedToOwner);
    }
}

public sealed class EfVariationWorkspace(BuildZyncDbContext db) : IVariationWorkspace
{
    public async Task<IReadOnlyList<VariationRequest>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbVariationRequest>().AsNoTracking()
            .Where(v => v.ProjectId == dbProjectId)
            .OrderBy(v => v.CreatedAt)
            .ToListAsync(cancellationToken);

        var variationIds = rows.Select(v => v.Id).ToList();
        var linesByVar = (await db.Set<DbVariationLineItem>().AsNoTracking()
            .Where(l => variationIds.Contains(l.VariationId))
            .ToListAsync(cancellationToken))
            .GroupBy(l => l.VariationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return rows.Select(v =>
        {
            linesByVar.TryGetValue(v.Id, out var lines);
            return MapVariation(v, lines ?? []);
        }).ToList();
    }

    public async Task<VariationRequest?> GetAsync(
        Guid projectId,
        Guid variationId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(variationId, "var");
        var row = await db.Set<DbVariationRequest>().AsNoTracking()
            .Where(v => v.ProjectId == dbProjectId && candidates.Contains(v.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbVariationRequest>().AsNoTracking()
                .Where(v => v.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(v => DbIdCodec.ToGuid(v.Id) == variationId);

        if (row is null)
        {
            return null;
        }

        var lines = await db.Set<DbVariationLineItem>().AsNoTracking()
            .Where(l => l.VariationId == row.Id)
            .ToListAsync(cancellationToken);

        return MapVariation(row, lines);
    }

    public void Save(VariationRequest variation)
    {
        ArgumentNullException.ThrowIfNull(variation);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, variation.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(variation.ProjectId);
            var initiatorId = DbIdCodec.ResolveUserIdAsync(db, variation.InitiatorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(variation.InitiatorUserId);
            var decidedById = variation.DecidedByOwnerUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, variation.DecidedByOwnerUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(variation.Id, "var");
            var existing = db.Set<DbVariationRequest>().FirstOrDefault(v => candidates.Contains(v.Id));
            var dbVarId = existing?.Id ?? DbIdCodec.ToDbId(variation.Id);

            if (existing is not null)
            {
                existing.Title = variation.Title;
                existing.Description = variation.Description;
                existing.CostImpactMinorUnits = variation.CostImpactMinorUnits;
                existing.TimeImpactDays = variation.TimeImpactDays;
                existing.Status = variation.Status.ToString();
                existing.OwnerApprovalStatus = variation.OwnerApprovalStatus.ToString();
                existing.ContractorApprovalStatus = variation.ContractorApprovalStatus.ToString();
                existing.AppliedToContract = variation.AppliedToContract;
                existing.ApprovedAt = variation.ApprovedAt;
                existing.DecidedByOwnerUserId = decidedById;
                existing.RejectionReason = variation.RejectionReason;
                existing.ProposalVersion = variation.ProposalVersion;
                existing.RowVersion = variation.RowVersion;
            }
            else
            {
                db.Set<DbVariationRequest>().Add(new DbVariationRequest
                {
                    Id = dbVarId,
                    ProjectId = projectId,
                    RequestCode = variation.RequestCode,
                    Title = variation.Title,
                    Description = variation.Description,
                    CostImpactMinorUnits = variation.CostImpactMinorUnits,
                    TimeImpactDays = variation.TimeImpactDays,
                    InitiatorRole = variation.InitiatorRole.ToString(),
                    InitiatorUserId = initiatorId,
                    Status = variation.Status.ToString(),
                    OwnerApprovalStatus = variation.OwnerApprovalStatus.ToString(),
                    ContractorApprovalStatus = variation.ContractorApprovalStatus.ToString(),
                    AppliedToContract = variation.AppliedToContract,
                    ApprovedAt = variation.ApprovedAt,
                    DecidedByOwnerUserId = decidedById,
                    RejectionReason = variation.RejectionReason,
                    ProposalVersion = variation.ProposalVersion,
                    CreatedAt = variation.CreatedAt,
                    RowVersion = variation.RowVersion
                });
            }

            foreach (var line in variation.Lines)
            {
                var lineId = DbIdCodec.ToDbId(line.Id);
                if (!db.Set<DbVariationLineItem>().Any(l => l.Id == lineId))
                {
                    db.Set<DbVariationLineItem>().Add(new DbVariationLineItem
                    {
                        Id = lineId,
                        VariationId = dbVarId,
                        LineCode = line.LineCode,
                        ItemDescription = line.ItemDescription,
                        Qty = line.Qty,
                        Unit = line.Unit,
                        UnitRateMinorUnits = line.UnitRateMinorUnits,
                        AmountMinorUnits = line.AmountMinorUnits,
                        CreatedAt = line.CreatedAt
                    });
                }
            }
        });
    }

    public async Task<IReadOnlyList<ContractAdjustmentEntry>> ListAdjustmentsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbContractAdjustmentEntry>().AsNoTracking()
            .Where(a => a.ProjectId == dbProjectId)
            .OrderBy(a => a.PostedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(a =>
        {
            var sourceType = Enum.TryParse<ContractAdjustmentSourceType>(a.SourceType, ignoreCase: true, out var st)
                ? st
                : default;
            return new ContractAdjustmentEntry(
                Id: DbIdCodec.ToGuid(a.Id),
                ProjectId: DbIdCodec.ToGuid(a.ProjectId),
                AgreementId: DbIdCodec.ToGuid(a.AgreementId),
                SourceType: sourceType,
                SourceId: DbIdCodec.ToGuid(a.SourceId),
                AmountMinorUnits: a.AmountMinorUnits,
                PostedByUserId: DbIdCodec.ToGuid(a.PostedByUserId),
                ApprovedByOwnerUserId: string.IsNullOrWhiteSpace(a.ApprovedByOwnerUserId)
                    ? null
                    : DbIdCodec.ToGuid(a.ApprovedByOwnerUserId),
                ReversesEntryId: string.IsNullOrWhiteSpace(a.ReversesEntryId)
                    ? null
                    : DbIdCodec.ToGuid(a.ReversesEntryId),
                PostedAt: a.PostedAt);
        }).ToList();
    }

    public void SaveAdjustment(ContractAdjustmentEntry adjustment)
    {
        ArgumentNullException.ThrowIfNull(adjustment);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, adjustment.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(adjustment.ProjectId);
            var postedBy = DbIdCodec.ResolveUserIdAsync(db, adjustment.PostedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(adjustment.PostedByUserId);
            var approvedBy = adjustment.ApprovedByOwnerUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, adjustment.ApprovedByOwnerUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var agCandidates = DbIdCodec.CandidateIds(adjustment.AgreementId, "agr");
            var agreementId = db.Set<DbAgreement>()
                .Where(a => agCandidates.Contains(a.Id) || a.ProjectId == projectId)
                .Select(a => a.Id)
                .FirstOrDefault() ?? DbIdCodec.ToDbId(adjustment.AgreementId);

            var id = DbIdCodec.ToDbId(adjustment.Id);
            if (!db.Set<DbContractAdjustmentEntry>().Any(a => a.Id == id))
            {
                db.Set<DbContractAdjustmentEntry>().Add(new DbContractAdjustmentEntry
                {
                    Id = id,
                    ProjectId = projectId,
                    AgreementId = agreementId,
                    SourceType = adjustment.SourceType.ToString(),
                    SourceId = DbIdCodec.ToDbId(adjustment.SourceId),
                    AmountMinorUnits = adjustment.AmountMinorUnits,
                    PostedByUserId = postedBy,
                    ApprovedByOwnerUserId = approvedBy,
                    ReversesEntryId = adjustment.ReversesEntryId.HasValue
                        ? DbIdCodec.ToDbId(adjustment.ReversesEntryId.Value)
                        : null,
                    PostedAt = adjustment.PostedAt
                });
            }
        });
    }

    private static VariationRequest MapVariation(
        DbVariationRequest row,
        IReadOnlyList<DbVariationLineItem> lines)
    {
        var initiatorRole = Enum.TryParse<VariationInitiatorRole>(row.InitiatorRole, ignoreCase: true, out var ir)
            ? ir
            : VariationInitiatorRole.ContractorPm;
        var status = ExecutionStatusNormalizer.ParseVariationStatus(row.Status);
        var ownerDecision = Enum.TryParse<VariationPartyDecision>(row.OwnerApprovalStatus, ignoreCase: true, out var od)
            ? od
            : VariationPartyDecision.Pending;
        var contractorDecision = Enum.TryParse<VariationPartyDecision>(row.ContractorApprovalStatus, ignoreCase: true, out var cd)
            ? cd
            : VariationPartyDecision.Pending;

        return new VariationRequest(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            RequestCode: row.RequestCode,
            Title: row.Title,
            Description: row.Description,
            CostImpactMinorUnits: row.CostImpactMinorUnits,
            TimeImpactDays: row.TimeImpactDays,
            InitiatorRole: initiatorRole,
            InitiatorUserId: DbIdCodec.ToGuid(row.InitiatorUserId),
            Status: status,
            OwnerApprovalStatus: ownerDecision,
            ContractorApprovalStatus: contractorDecision,
            AppliedToContract: row.AppliedToContract,
            ApprovedAt: row.ApprovedAt,
            DecidedByOwnerUserId: string.IsNullOrWhiteSpace(row.DecidedByOwnerUserId)
                ? null
                : DbIdCodec.ToGuid(row.DecidedByOwnerUserId),
            RejectionReason: row.RejectionReason,
            ProposalVersion: Math.Max(1, row.ProposalVersion),
            RowVersion: row.RowVersion,
            CreatedAt: row.CreatedAt,
            Lines: lines.Select(l => new VariationLineItem(
                Id: DbIdCodec.ToGuid(l.Id),
                VariationId: DbIdCodec.ToGuid(l.VariationId),
                LineCode: l.LineCode,
                ItemDescription: l.ItemDescription,
                Qty: l.Qty,
                Unit: l.Unit,
                UnitRateMinorUnits: l.UnitRateMinorUnits,
                AmountMinorUnits: l.AmountMinorUnits,
                CreatedAt: l.CreatedAt)).ToList());
    }
}

public sealed class EfClaimWorkspace(BuildZyncDbContext db) : IClaimWorkspace
{
    public async Task<IReadOnlyList<MilestoneClaim>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbMilestoneClaim>().AsNoTracking()
            .Where(c => c.ProjectId == dbProjectId)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

        var claimIds = rows.Select(c => c.Id).ToList();
        var linesByClaim = (await db.Set<DbClaimLineItem>().AsNoTracking()
            .Where(l => claimIds.Contains(l.ClaimId))
            .ToListAsync(cancellationToken))
            .GroupBy(l => l.ClaimId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return rows.Select(c =>
        {
            linesByClaim.TryGetValue(c.Id, out var lines);
            return MapClaim(c, lines ?? []);
        }).ToList();
    }

    public async Task<MilestoneClaim?> GetAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(claimId, "clm");
        var row = await db.Set<DbMilestoneClaim>().AsNoTracking()
            .Where(c => c.ProjectId == dbProjectId && candidates.Contains(c.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbMilestoneClaim>().AsNoTracking()
                .Where(c => c.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(c => DbIdCodec.ToGuid(c.Id) == claimId);

        if (row is null)
        {
            return null;
        }

        var lines = await db.Set<DbClaimLineItem>().AsNoTracking()
            .Where(l => l.ClaimId == row.Id)
            .ToListAsync(cancellationToken);

        return MapClaim(row, lines);
    }

    public void Save(MilestoneClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, claim.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(claim.ProjectId);
            string? milestoneId = null;
            if (claim.MilestoneId.HasValue)
            {
                var msCandidates = DbIdCodec.CandidateIds(claim.MilestoneId.Value, "ms");
                milestoneId = db.Set<DbMilestone>().Where(m => msCandidates.Contains(m.Id)).Select(m => m.Id).FirstOrDefault();
            }

            var approvedBy = claim.ApprovedByOwnerUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, claim.ApprovedByOwnerUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var candidates = DbIdCodec.CandidateIds(claim.Id, "clm");
            var existing = db.Set<DbMilestoneClaim>().FirstOrDefault(c => candidates.Contains(c.Id));
            var dbClaimId = existing?.Id ?? DbIdCodec.ToDbId(claim.Id);

            if (existing is not null)
            {
                existing.Status = claim.Status.ToString();
                existing.SubmittedAt = claim.SubmittedAt ?? existing.SubmittedAt;
                existing.ApprovedAt = claim.ApprovedAt;
                existing.RejectionReason = claim.RejectionReason;
                existing.ApprovedByOwnerUserId = approvedBy;
                existing.BaseAmountMinorUnits = claim.BaseAmountMinorUnits;
                existing.VariationAmountMinorUnits = claim.VariationAmountMinorUnits;
                existing.UnforeseenAmountMinorUnits = claim.UnforeseenAmountMinorUnits;
                existing.TotalClaimedMinorUnits = claim.TotalClaimedMinorUnits;
                existing.RowVersion = claim.RowVersion;
            }
            else
            {
                db.Set<DbMilestoneClaim>().Add(new DbMilestoneClaim
                {
                    Id = dbClaimId,
                    ProjectId = projectId,
                    MilestoneId = milestoneId,
                    ClaimNumber = claim.ClaimNumber,
                    ClaimType = claim.ClaimType.ToString(),
                    BaseAmountMinorUnits = claim.BaseAmountMinorUnits,
                    VariationAmountMinorUnits = claim.VariationAmountMinorUnits,
                    UnforeseenAmountMinorUnits = claim.UnforeseenAmountMinorUnits,
                    TotalClaimedMinorUnits = claim.TotalClaimedMinorUnits,
                    Status = claim.Status.ToString(),
                    SubmittedAt = claim.SubmittedAt,
                    ApprovedAt = claim.ApprovedAt,
                    RejectionReason = claim.RejectionReason,
                    CreatedAt = claim.CreatedAt,
                    SourceReferenceId = claim.SourceReferenceId?.ToString("D"),
                    ApprovedByOwnerUserId = approvedBy,
                    RowVersion = claim.RowVersion
                });
            }

            foreach (var line in claim.Lines)
            {
                var lineId = DbIdCodec.ToDbId(line.Id);
                if (!db.Set<DbClaimLineItem>().Any(l => l.Id == lineId))
                {
                    db.Set<DbClaimLineItem>().Add(new DbClaimLineItem
                    {
                        Id = lineId,
                        ClaimId = dbClaimId,
                        SourceType = line.SourceType.ToString(),
                        SourceId = line.SourceId?.ToString("D"),
                        Description = line.Description,
                        AmountMinorUnits = line.AmountMinorUnits,
                        Category = line.Category.ToString(),
                        CreatedAt = line.CreatedAt
                    });
                }
            }
        });
    }

    private static MilestoneClaim MapClaim(
        DbMilestoneClaim row,
        IReadOnlyList<DbClaimLineItem> lines)
    {
        var claimType = Enum.TryParse<ClaimType>(row.ClaimType, ignoreCase: true, out var ct)
            ? ct
            : default;
        var status = ExecutionStatusNormalizer.ParseClaimStatus(row.Status);

        return new MilestoneClaim(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            MilestoneId: string.IsNullOrWhiteSpace(row.MilestoneId) ? null : DbIdCodec.ToGuid(row.MilestoneId),
            ClaimNumber: row.ClaimNumber,
            ClaimType: claimType,
            BaseAmountMinorUnits: row.BaseAmountMinorUnits,
            VariationAmountMinorUnits: row.VariationAmountMinorUnits,
            UnforeseenAmountMinorUnits: row.UnforeseenAmountMinorUnits,
            TotalClaimedMinorUnits: row.TotalClaimedMinorUnits,
            Status: status,
            SubmittedAt: status == ClaimStatus.Draft ? null : row.SubmittedAt,
            ApprovedAt: row.ApprovedAt,
            RejectionReason: row.RejectionReason,
            SourceReferenceId: string.IsNullOrWhiteSpace(row.SourceReferenceId) ? null : DbIdCodec.ToGuid(row.SourceReferenceId),
            ApprovedByOwnerUserId: string.IsNullOrWhiteSpace(row.ApprovedByOwnerUserId) ? null : DbIdCodec.ToGuid(row.ApprovedByOwnerUserId),
            ClaimVersion: (int)Math.Max(1, row.RowVersion),
            RowVersion: row.RowVersion,
            CreatedAt: row.CreatedAt,
            Lines: lines.Select(l =>
            {
                var stype = Enum.TryParse<ClaimLineSourceType>(l.SourceType, ignoreCase: true, out var s)
                    ? s
                    : ClaimLineSourceType.Milestone;
                var cat = Enum.TryParse<ClaimLineCategory>(l.Category, ignoreCase: true, out var c)
                    ? c
                    : default;
                return new ClaimLineItem(
                    Id: DbIdCodec.ToGuid(l.Id),
                    ClaimId: DbIdCodec.ToGuid(l.ClaimId),
                    SourceType: stype,
                    SourceId: string.IsNullOrWhiteSpace(l.SourceId) ? null : DbIdCodec.ToGuid(l.SourceId),
                    Description: l.Description,
                    AmountMinorUnits: l.AmountMinorUnits,
                    Category: cat,
                    CreatedAt: l.CreatedAt);
            }).ToList());
    }
}

public sealed class EfPaymentProofWorkspace(BuildZyncDbContext db) : IPaymentProofWorkspace
{
    public async Task<IReadOnlyList<ExternalPaymentRecord>> ListForClaimAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbExternalPaymentRecord>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => DbIdCodec.ToGuid(r.ClaimId) == claimId)
            .Select(MapRecord)
            .ToList();
    }

    public async Task<ExternalPaymentRecord?> GetAsync(
        Guid projectId,
        Guid paymentRecordId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(paymentRecordId, "pay");
        var row = await db.Set<DbExternalPaymentRecord>().AsNoTracking()
            .Where(r => r.ProjectId == dbProjectId && candidates.Contains(r.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbExternalPaymentRecord>().AsNoTracking()
                .Where(r => r.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(r => DbIdCodec.ToGuid(r.Id) == paymentRecordId);

        return row is null ? null : MapRecord(row);
    }

    public async Task<IReadOnlyList<PaymentAllocation>> ListAllocationsForClaimAsync(
        Guid claimId,
        CancellationToken cancellationToken = default)
    {
        var claimCandidates = DbIdCodec.CandidateIds(claimId, "clm");
        var dbClaimId = await db.Set<DbMilestoneClaim>().AsNoTracking()
            .Where(c => claimCandidates.Contains(c.Id))
            .Select(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? DbIdCodec.ToDbId(claimId);

        var rows = await db.Set<DbPaymentAllocation>().AsNoTracking()
            .Where(a => a.ClaimId == dbClaimId)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(a => new PaymentAllocation(
            Id: DbIdCodec.ToGuid(a.Id),
            PaymentEventId: DbIdCodec.ToGuid(a.PaymentEventId),
            ClaimId: DbIdCodec.ToGuid(a.ClaimId),
            AllocatedAmountMinorUnits: a.AllocatedAmountMinorUnits,
            AllocatedByUserId: DbIdCodec.ToGuid(a.AllocatedByUserId),
            CreatedAt: a.CreatedAt)).ToList();
    }

    public async Task<IReadOnlyList<ExternalPaymentEvent>> ListEventsForProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbExternalPaymentEvent>().AsNoTracking()
            .Where(e => e.ProjectId == dbProjectId)
            .OrderBy(e => e.OccurredAt)
            .ToListAsync(cancellationToken);

        return rows.Select(e =>
        {
            var eventType = Enum.TryParse<ExternalPaymentEventType>(e.EventType, ignoreCase: true, out var et)
                ? et
                : default;
            return new ExternalPaymentEvent(
                Id: DbIdCodec.ToGuid(e.Id),
                ProjectId: DbIdCodec.ToGuid(e.ProjectId),
                ClaimId: string.IsNullOrWhiteSpace(e.ClaimId) ? null : DbIdCodec.ToGuid(e.ClaimId),
                PaymentRecordId: string.IsNullOrWhiteSpace(e.PaymentRecordId) ? null : DbIdCodec.ToGuid(e.PaymentRecordId),
                ActorUserId: DbIdCodec.ToGuid(e.ActorUserId),
                ActorRole: e.ActorRole,
                EventType: eventType,
                AmountMinorUnits: e.AmountMinorUnits,
                OccurredAt: e.OccurredAt);
        }).ToList();
    }

    public void Save(
        ExternalPaymentRecord record,
        ExternalPaymentEvent paymentEvent,
        PaymentAllocation? allocation = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(paymentEvent);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, record.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(record.ProjectId);
            var claimCandidates = DbIdCodec.CandidateIds(record.ClaimId, "clm");
            var claimId = db.Set<DbMilestoneClaim>().Where(c => claimCandidates.Contains(c.Id)).Select(c => c.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(record.ClaimId);

            string? slipAssetId = null;
            if (record.SlipFileAssetId.HasValue)
            {
                var faCandidates = DbIdCodec.CandidateIds(record.SlipFileAssetId.Value, "fa");
                slipAssetId = db.Set<DbFileAsset>().Where(f => faCandidates.Contains(f.Id)).Select(f => f.Id).FirstOrDefault();
            }

            var verifiedBy = record.VerifiedByPmUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, record.VerifiedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            var recCandidates = DbIdCodec.CandidateIds(record.Id, "pay");
            var existing = db.Set<DbExternalPaymentRecord>().FirstOrDefault(r => recCandidates.Contains(r.Id));
            var dbRecordId = existing?.Id ?? DbIdCodec.ToDbId(record.Id);

            if (existing is not null)
            {
                existing.PmVerificationStatus = record.PmVerificationStatus.ToString();
                existing.VerifiedByPmUserId = verifiedBy;
                existing.VerifiedAt = record.VerifiedAt;
                existing.ReceivedAmountMinorUnits = record.ReceivedAmountMinorUnits;
                existing.ReconciledAt = record.ReconciledAt;
                existing.Notes = record.Notes;
                existing.RowVersion += 1;
            }
            else
            {
                db.Set<DbExternalPaymentRecord>().Add(new DbExternalPaymentRecord
                {
                    Id = dbRecordId,
                    ClaimId = claimId,
                    ProjectId = projectId,
                    PaymentRef = record.PaymentRef,
                    PaymentMethod = record.PaymentMethod.ToString(),
                    BankName = record.BankName,
                    AmountPaidMinorUnits = record.AmountPaidMinorUnits,
                    PaymentDate = record.PaymentDate,
                    SlipImageUrl = record.SlipObjectKey,
                    SlipFileAssetId = slipAssetId,
                    PmVerificationStatus = record.PmVerificationStatus.ToString(),
                    VerifiedByPmUserId = verifiedBy,
                    VerifiedAt = record.VerifiedAt,
                    ReceivedAmountMinorUnits = record.ReceivedAmountMinorUnits,
                    ReconciledAt = record.ReconciledAt,
                    Notes = record.Notes,
                    CreatedAt = record.CreatedAt
                });
            }

            var eventId = DbIdCodec.ToDbId(paymentEvent.Id);
            var eventActorId = DbIdCodec.ResolveUserIdAsync(db, paymentEvent.ActorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(paymentEvent.ActorUserId);
            if (!db.Set<DbExternalPaymentEvent>().Any(e => e.Id == eventId))
            {
                db.Set<DbExternalPaymentEvent>().Add(new DbExternalPaymentEvent
                {
                    Id = eventId,
                    ProjectId = projectId,
                    ClaimId = claimId,
                    PaymentRecordId = dbRecordId,
                    ActorUserId = eventActorId,
                    ActorRole = paymentEvent.ActorRole,
                    EventType = paymentEvent.EventType.ToString(),
                    AmountMinorUnits = paymentEvent.AmountMinorUnits,
                    OccurredAt = paymentEvent.OccurredAt
                });
            }

            if (allocation is not null)
            {
                var allocId = DbIdCodec.ToDbId(allocation.Id);
                var allocUser = DbIdCodec.ResolveUserIdAsync(db, allocation.AllocatedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                    ?? DbIdCodec.ToDbId(allocation.AllocatedByUserId);
                if (!db.Set<DbPaymentAllocation>().Any(a => a.Id == allocId))
                {
                    db.Set<DbPaymentAllocation>().Add(new DbPaymentAllocation
                    {
                        Id = allocId,
                        PaymentEventId = eventId,
                        ClaimId = claimId,
                        AllocatedAmountMinorUnits = allocation.AllocatedAmountMinorUnits,
                        AllocatedByUserId = allocUser,
                        CreatedAt = allocation.CreatedAt
                    });
                }
            }
        });
    }

    public void SaveReconcile(
        MilestoneClaim claim,
        ExternalPaymentEvent reconcileEvent,
        IReadOnlyList<ExternalPaymentRecord> stampedProofs)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(reconcileEvent);
        ArgumentNullException.ThrowIfNull(stampedProofs);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, claim.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(claim.ProjectId);
            var claimCandidates = DbIdCodec.CandidateIds(claim.Id, "clm");
            var existingClaim = db.Set<DbMilestoneClaim>().FirstOrDefault(c => claimCandidates.Contains(c.Id));
            if (existingClaim is not null)
            {
                existingClaim.Status = claim.Status.ToString();
                existingClaim.RowVersion = claim.RowVersion;
            }

            foreach (var proof in stampedProofs)
            {
                var candidates = DbIdCodec.CandidateIds(proof.Id, "pay");
                var existingProof = db.Set<DbExternalPaymentRecord>().FirstOrDefault(p => candidates.Contains(p.Id));
                if (existingProof is not null)
                {
                    existingProof.PmVerificationStatus = proof.PmVerificationStatus.ToString();
                    existingProof.ReconciledAt = proof.ReconciledAt;
                }
            }

            var eventId = DbIdCodec.ToDbId(reconcileEvent.Id);
            var eventActorId = DbIdCodec.ResolveUserIdAsync(db, reconcileEvent.ActorUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(reconcileEvent.ActorUserId);
            if (!db.Set<DbExternalPaymentEvent>().Any(e => e.Id == eventId))
            {
                db.Set<DbExternalPaymentEvent>().Add(new DbExternalPaymentEvent
                {
                    Id = eventId,
                    ProjectId = projectId,
                    ClaimId = existingClaim?.Id ?? DbIdCodec.ToDbId(claim.Id),
                    PaymentRecordId = null,
                    ActorUserId = eventActorId,
                    ActorRole = reconcileEvent.ActorRole,
                    EventType = reconcileEvent.EventType.ToString(),
                    AmountMinorUnits = reconcileEvent.AmountMinorUnits,
                    OccurredAt = reconcileEvent.OccurredAt
                });
            }
        });
    }

    private static ExternalPaymentRecord MapRecord(DbExternalPaymentRecord row)
    {
        var method = Enum.TryParse<PaymentMethod>(row.PaymentMethod, ignoreCase: true, out var pm)
            ? pm
            : PaymentMethod.BankTransfer;
        var status = ExecutionStatusNormalizer.ParsePmVerificationStatus(row.PmVerificationStatus);

        return new ExternalPaymentRecord(
            Id: DbIdCodec.ToGuid(row.Id),
            ClaimId: DbIdCodec.ToGuid(row.ClaimId),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            PaymentRef: row.PaymentRef,
            PaymentMethod: method,
            BankName: row.BankName,
            AmountPaidMinorUnits: row.AmountPaidMinorUnits,
            PaymentDate: row.PaymentDate,
            SlipObjectKey: row.SlipImageUrl,
            SlipFileAssetId: string.IsNullOrWhiteSpace(row.SlipFileAssetId) ? null : DbIdCodec.ToGuid(row.SlipFileAssetId),
            PmVerificationStatus: status,
            VerifiedByPmUserId: string.IsNullOrWhiteSpace(row.VerifiedByPmUserId) ? null : DbIdCodec.ToGuid(row.VerifiedByPmUserId),
            VerifiedAt: row.VerifiedAt,
            ReceivedAmountMinorUnits: row.ReceivedAmountMinorUnits,
            ReconciledAt: row.ReconciledAt,
            Notes: row.Notes,
            CreatedAt: row.CreatedAt);
    }
}
