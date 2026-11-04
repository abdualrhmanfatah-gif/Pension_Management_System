using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PensionMS.Core.Entities;
using PensionMS.Infrastructure.Data;

namespace PensionMS.Tests;

public class RankConfigurationTests
{
    [Fact]
    public void Seed_MatchesApprovedOrderNamesAndExistingSalaries()
    {
        var expected = new (int Id, string Name, decimal Salary)[]
        {
            (11, "جندي", 65000), (12, "عريف", 75000), (13, "رقيب ثاني", 85000),
            (14, "رقيب اول", 95000), (15, "مساعد", 105000), (16, "مساعد ثاني", 110000),
            (17, "مساعد اول", 115000), (1, "ملازم ثاني", 120000), (2, "ملازم أول", 135000),
            (3, "نقيب", 150000), (4, "رائد", 165000), (5, "مقدم", 180000),
            (6, "عقيد", 200000), (7, "عميد", 225000), (8, "لواء", 250000),
            (9, "فريق", 280000), (10, "فريق أول", 320000)
        };
        // قراءة نموذج التصميم الفعلي فقط؛ لا يُفتح اتصال بقاعدة بيانات.
        using var db = new PensionDbContext(new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer("Server=(local);Database=RankMetadataOnly;Integrated Security=True;TrustServerCertificate=True")
            .Options);
        var seed = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Rank))!.GetSeedData()
            .OrderBy(row => (int)row[nameof(Rank.RankLevel)]!).ToList();

        Assert.Equal(expected.Length, seed.Count);
        for (var index = 0; index < expected.Length; index++)
        {
            var row = seed[index];
            Assert.Equal(expected[index].Id, row[nameof(Rank.RankID)]);
            Assert.Equal(expected[index].Name, row[nameof(Rank.RankName)]);
            Assert.Equal(index + 1, row[nameof(Rank.RankLevel)]);
            Assert.Equal(expected[index].Salary, row[nameof(Rank.BaseSalary)]);
            Assert.Equal(new DateTime(2024, 1, 1), row[nameof(Rank.CreatedAt)]);
            Assert.Null(row[nameof(Rank.UpdatedAt)]);
        }
    }
}
