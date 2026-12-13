import { Card, Typography } from 'antd';

const { Title, Paragraph } = Typography;

/** Temporary page for routes whose full migration lands in a later M12 issue. */
export default function PlaceholderPage({ title }: { title: string }) {
  return (
    <main>
      <Title level={3}>{title}</Title>
      <Card>
        <Paragraph type="secondary">
          This page is being migrated to the React frontend as part of the M12
          separation milestone.
        </Paragraph>
      </Card>
    </main>
  );
}
