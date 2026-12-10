using BuildZync.Domain.Modules.ActiveProject;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Communications;
using BuildZync.Domain.Modules.DecisionsVariations;
using BuildZync.Domain.Modules.Documents;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.PlanningQuality;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Domain.Tests;

public class ActiveProjectModuleCatalogTests
{
    [Fact]
    public void Catalog_Contains_All_Dev2_Active_Modules()
    {
        Assert.Equal("Dev2", ActiveProjectModuleCatalog.OwnerDeveloper);
        Assert.Equal(8, ActiveProjectModuleCatalog.ModuleNames.Count);

        Assert.True(ActiveProjectModuleCatalog.Contains(PlanningQualityModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(FieldOperationsModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(ProcurementModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(DocumentsModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(FinanceModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(DecisionsVariationsModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(HandoverReviewsModule.Name));
        Assert.True(ActiveProjectModuleCatalog.Contains(CommunicationsModule.Name));
    }

    [Fact]
    public void AdminGovernance_Is_Owned_By_Dev2()
    {
        Assert.Equal("Dev2", AdminGovernanceModule.OwnerDeveloper);
        Assert.Equal("AdminGovernance", AdminGovernanceModule.Name);
    }
}
