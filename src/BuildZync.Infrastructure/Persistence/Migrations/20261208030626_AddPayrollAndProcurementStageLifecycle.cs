using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollAndProcurementStageLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE workforce_members ADD COLUMN IF NOT EXISTS assigned_project_id character varying(64);
                ALTER TABLE variation_requests ADD COLUMN IF NOT EXISTS related_milestone_id character varying(64);
                ALTER TABLE owner_decision_items ADD COLUMN IF NOT EXISTS milestone_id character varying(64);

                ALTER TABLE material_requests ADD COLUMN IF NOT EXISTS linked_claim_id character varying(64);
                ALTER TABLE material_requests ADD COLUMN IF NOT EXISTS pm_decision_notes text;

                ALTER TABLE external_purchase_orders ADD COLUMN IF NOT EXISTS expense_id character varying(64);
                ALTER TABLE external_purchase_orders ADD COLUMN IF NOT EXISTS linked_variation_id character varying(64);
                ALTER TABLE external_purchase_orders ADD COLUMN IF NOT EXISTS milestone_id character varying(64);
                ALTER TABLE external_purchase_orders ADD COLUMN IF NOT EXISTS paid_at timestamptz;
                ALTER TABLE external_purchase_orders ADD COLUMN IF NOT EXISTS payment_status character varying(32) NOT NULL DEFAULT 'PendingDisbursement';

                ALTER TABLE contractor_expenses ADD COLUMN IF NOT EXISTS milestone_id character varying(64);

                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS milestone_id character varying(64);
                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS overtime_hours numeric(4,2) NOT NULL DEFAULT 0.00;
                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS payroll_expense_id character varying(64);
                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS payroll_settled_at timestamptz;
                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS settled_by_user_id character varying(64);
                ALTER TABLE attendance_records ADD COLUMN IF NOT EXISTS task_id character varying(64);

                CREATE INDEX IF NOT EXISTS "IX_attendance_records_project_id_payroll_settled_at"
                    ON attendance_records (project_id, payroll_settled_at);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS "IX_attendance_records_project_id_payroll_settled_at";

                ALTER TABLE workforce_members DROP COLUMN IF EXISTS assigned_project_id;
                ALTER TABLE variation_requests DROP COLUMN IF EXISTS related_milestone_id;
                ALTER TABLE owner_decision_items DROP COLUMN IF EXISTS milestone_id;

                ALTER TABLE material_requests DROP COLUMN IF EXISTS linked_claim_id;
                ALTER TABLE material_requests DROP COLUMN IF EXISTS pm_decision_notes;

                ALTER TABLE external_purchase_orders DROP COLUMN IF EXISTS expense_id;
                ALTER TABLE external_purchase_orders DROP COLUMN IF EXISTS linked_variation_id;
                ALTER TABLE external_purchase_orders DROP COLUMN IF EXISTS milestone_id;
                ALTER TABLE external_purchase_orders DROP COLUMN IF EXISTS paid_at;
                ALTER TABLE external_purchase_orders DROP COLUMN IF EXISTS payment_status;

                ALTER TABLE contractor_expenses DROP COLUMN IF EXISTS milestone_id;

                ALTER TABLE attendance_records DROP COLUMN IF EXISTS milestone_id;
                ALTER TABLE attendance_records DROP COLUMN IF EXISTS overtime_hours;
                ALTER TABLE attendance_records DROP COLUMN IF EXISTS payroll_expense_id;
                ALTER TABLE attendance_records DROP COLUMN IF EXISTS payroll_settled_at;
                ALTER TABLE attendance_records DROP COLUMN IF EXISTS settled_by_user_id;
                ALTER TABLE attendance_records DROP COLUMN IF EXISTS task_id;
                """);
        }
    }
}
