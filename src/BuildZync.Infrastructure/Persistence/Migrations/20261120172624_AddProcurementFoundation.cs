using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProcurementFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "external_vendors",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vendor_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    contact_person = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    email = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: true),
                    address = table.Column<string>(type: "text", nullable: false),
                    tax_reg_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    rating = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: false, defaultValue: 4.50m),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_vendors", x => x.id);
                    table.ForeignKey(
                        name: "FK_external_vendors_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "material_requests",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    requested_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    material_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    specification = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requested_qty = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    need_by_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requires_owner_selection = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    selection_category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    linked_decision_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    selection_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "NotRequired"),
                    selected_option_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    reviewed_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_material_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_material_requests_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_requests_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_requests_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_requests_users_reviewed_by_pm_user_id",
                        column: x => x.reviewed_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "external_purchase_orders",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vendor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    po_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    material_request_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    items = table.Column<string>(type: "jsonb", nullable: false),
                    total_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "LKR"),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    expected_delivery_date = table.Column<DateOnly>(type: "date", nullable: false),
                    issued_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_purchase_orders", x => x.id);
                    table.ForeignKey(
                        name: "FK_external_purchase_orders_external_vendors_vendor_id",
                        column: x => x.vendor_id,
                        principalTable: "external_vendors",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_purchase_orders_material_requests_material_request~",
                        column: x => x.material_request_id,
                        principalTable: "material_requests",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_purchase_orders_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_purchase_orders_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_purchase_orders_users_issued_by_user_id",
                        column: x => x.issued_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "vendor_quote_records",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vendor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    material_request_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    quoted_total_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    recorded_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vendor_quote_records", x => x.id);
                    table.CheckConstraint("ck_vendor_quote_records_quoted_total_minor_units", "quoted_total_minor_units IS NULL OR quoted_total_minor_units >= 0");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_external_vendors_vendor_id",
                        column: x => x.vendor_id,
                        principalTable: "external_vendors",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_material_requests_material_request_id",
                        column: x => x.material_request_id,
                        principalTable: "material_requests",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_quote_records_users_recorded_by_pm_user_id",
                        column: x => x.recorded_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "material_receipts",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    po_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    gate_keeper_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    grn_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    received_date = table.Column<DateOnly>(type: "date", nullable: false),
                    delivery_note_no = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    vehicle_no = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    items_received = table.Column<string>(type: "jsonb", nullable: false),
                    condition_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    delivery_slip_photo_url = table.Column<string>(type: "text", nullable: false),
                    discrepancies_note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    review_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Submitted"),
                    published_to_owner = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    reviewed_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_material_receipts", x => x.id);
                    table.ForeignKey(
                        name: "FK_material_receipts_external_purchase_orders_po_id",
                        column: x => x.po_id,
                        principalTable: "external_purchase_orders",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_receipts_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_receipts_users_gate_keeper_user_id",
                        column: x => x.gate_keeper_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_receipts_users_reviewed_by_pm_user_id",
                        column: x => x.reviewed_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "purchase_order_lines",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purchase_order_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    material_request_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    item_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    item_description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ordered_qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    unit_rate_minor_units = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    line_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_order_lines", x => x.id);
                    table.CheckConstraint("ck_purchase_order_lines_line_amount_minor_units", "line_amount_minor_units >= 0");
                    table.CheckConstraint("ck_purchase_order_lines_ordered_qty", "ordered_qty > 0");
                    table.CheckConstraint("ck_purchase_order_lines_unit_rate_minor_units", "unit_rate_minor_units >= 0");
                    table.ForeignKey(
                        name: "FK_purchase_order_lines_external_purchase_orders_purchase_orde~",
                        column: x => x.purchase_order_id,
                        principalTable: "external_purchase_orders",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_purchase_order_lines_material_requests_material_request_id",
                        column: x => x.material_request_id,
                        principalTable: "material_requests",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "vendor_invoice_records",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purchase_order_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    vendor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    invoice_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    invoice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vendor_invoice_records", x => x.id);
                    table.CheckConstraint("ck_vendor_invoice_records_invoice_amount_minor_units", "invoice_amount_minor_units >= 0");
                    table.ForeignKey(
                        name: "FK_vendor_invoice_records_external_purchase_orders_purchase_or~",
                        column: x => x.purchase_order_id,
                        principalTable: "external_purchase_orders",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_invoice_records_external_vendors_vendor_id",
                        column: x => x.vendor_id,
                        principalTable: "external_vendors",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_invoice_records_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_invoice_records_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_vendor_invoice_records_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "material_receipt_lines",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    receipt_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purchase_order_line_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    arrived_qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    accepted_qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    rejected_qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    damaged_qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_material_receipt_lines", x => x.id);
                    table.CheckConstraint("ck_material_receipt_lines_accepted_qty", "accepted_qty >= 0");
                    table.CheckConstraint("ck_material_receipt_lines_arrived_qty", "arrived_qty >= 0");
                    table.CheckConstraint("ck_material_receipt_lines_damaged_qty", "damaged_qty >= 0");
                    table.CheckConstraint("ck_material_receipt_lines_rejected_qty", "rejected_qty >= 0");
                    table.ForeignKey(
                        name: "FK_material_receipt_lines_material_receipts_receipt_id",
                        column: x => x.receipt_id,
                        principalTable: "material_receipts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_material_receipt_lines_purchase_order_lines_purchase_order_~",
                        column: x => x.purchase_order_line_id,
                        principalTable: "purchase_order_lines",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_issued_by_user_id",
                table: "external_purchase_orders",
                column: "issued_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_material_request_id",
                table: "external_purchase_orders",
                column: "material_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_org_id",
                table: "external_purchase_orders",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_po_number",
                table: "external_purchase_orders",
                column: "po_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_project_id",
                table: "external_purchase_orders",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_purchase_orders_vendor_id",
                table: "external_purchase_orders",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_vendors_org_id",
                table: "external_vendors",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipt_lines_purchase_order_line_id",
                table: "material_receipt_lines",
                column: "purchase_order_line_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipt_lines_receipt_id",
                table: "material_receipt_lines",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipts_gate_keeper_user_id",
                table: "material_receipts",
                column: "gate_keeper_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipts_grn_number",
                table: "material_receipts",
                column: "grn_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_material_receipts_po_id",
                table: "material_receipts",
                column: "po_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipts_project_id",
                table: "material_receipts",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_receipts_reviewed_by_pm_user_id",
                table: "material_receipts",
                column: "reviewed_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_requests_project_id",
                table: "material_requests",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_requests_requested_by_user_id",
                table: "material_requests",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_requests_reviewed_by_pm_user_id",
                table: "material_requests",
                column: "reviewed_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_material_requests_task_id",
                table: "material_requests",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_material_request_id",
                table: "purchase_order_lines",
                column: "material_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_purchase_order_id",
                table: "purchase_order_lines",
                column: "purchase_order_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_invoice_records_file_asset_id",
                table: "vendor_invoice_records",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_invoice_records_org_id_vendor_id_invoice_number",
                table: "vendor_invoice_records",
                columns: new[] { "org_id", "vendor_id", "invoice_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vendor_invoice_records_project_id",
                table: "vendor_invoice_records",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_invoice_records_purchase_order_id",
                table: "vendor_invoice_records",
                column: "purchase_order_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_invoice_records_vendor_id",
                table: "vendor_invoice_records",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_file_asset_id",
                table: "vendor_quote_records",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_material_request_id",
                table: "vendor_quote_records",
                column: "material_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_org_id",
                table: "vendor_quote_records",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_project_id",
                table: "vendor_quote_records",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_recorded_by_pm_user_id",
                table: "vendor_quote_records",
                column: "recorded_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_vendor_quote_records_vendor_id",
                table: "vendor_quote_records",
                column: "vendor_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "material_receipt_lines");

            migrationBuilder.DropTable(
                name: "vendor_invoice_records");

            migrationBuilder.DropTable(
                name: "vendor_quote_records");

            migrationBuilder.DropTable(
                name: "material_receipts");

            migrationBuilder.DropTable(
                name: "purchase_order_lines");

            migrationBuilder.DropTable(
                name: "external_purchase_orders");

            migrationBuilder.DropTable(
                name: "external_vendors");

            migrationBuilder.DropTable(
                name: "material_requests");
        }
    }
}
