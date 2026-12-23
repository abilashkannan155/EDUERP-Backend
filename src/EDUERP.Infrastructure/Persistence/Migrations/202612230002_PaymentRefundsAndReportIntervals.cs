using EDUERP.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EDUERP.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("202612230002_PaymentRefundsAndReportIntervals")]
public sealed class PaymentRefundsAndReportIntervals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
ALTER TABLE report_schedules ADD COLUMN interval_minutes integer NOT NULL DEFAULT 1440;
CREATE TABLE payment_refunds (
 id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE, branch_id uuid NULL,
 payment_intent_id uuid NOT NULL REFERENCES payment_intents(id) ON DELETE RESTRICT, idempotency_key text NOT NULL,
 amount_minor bigint NOT NULL, reason text NOT NULL, status text NOT NULL, provider_refund_id text NULL,
 created_by uuid NOT NULL REFERENCES asp_net_users(id), created_at timestamptz NOT NULL, updated_at timestamptz NULL,
 UNIQUE(tenant_id,payment_intent_id,idempotency_key)
);
CREATE INDEX ix_payment_refunds_provider_id ON payment_refunds(provider_refund_id);
ALTER TABLE payment_refunds ENABLE ROW LEVEL SECURITY;
ALTER TABLE payment_refunds FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_scope ON payment_refunds FOR ALL
USING (current_setting('app.is_platform_admin',true)='true' OR tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid)
WITH CHECK (current_setting('app.is_platform_admin',true)='true' OR (tenant_id=NULLIF(current_setting('app.tenant_id',true),'')::uuid AND (branch_id IS NULL OR NULLIF(current_setting('app.branch_id',true),'') IS NULL OR branch_id=NULLIF(current_setting('app.branch_id',true),'')::uuid)));
""");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS payment_refunds; ALTER TABLE report_schedules DROP COLUMN IF EXISTS interval_minutes;");
    }
}
