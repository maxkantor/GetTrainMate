import React from 'react';
import { Container, Typography, Box } from '@mui/material';
import { PageShell } from '@/components/layout/PageShell';

export const TermsPage: React.FC = () => {
  return (
    <PageShell variant="content" showBackLink>
      <Container maxWidth="md" disableGutters sx={{ maxWidth: '100%', py: 0 }}>
        <Typography variant="h1" component="h1" gutterBottom sx={{ fontSize: '1.75rem', fontWeight: 700 }}>
          Terms of Service
        </Typography>
        <Typography variant="body2" color="text.secondary" gutterBottom>
          Last updated: December 16, 2026
        </Typography>
        <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          1. Acceptance of Terms
        </Typography>
        <Typography variant="body1" paragraph>
          By accessing or using GetTrainMate, you agree to be bound by these Terms of Service. If
          you do not agree, please do not use our services.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          2. Description of Service
        </Typography>
        <Typography variant="body1" paragraph>
          GetTrainMate is a platform that connects people for fitness-first social discovery: workout
          partners, social connection, and dating where offered — based on sports, goals, location,
          availability, and the modes you choose. We provide matching, chat, and event features to
          help you find and coordinate with other members.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          3. Account and Eligibility
        </Typography>
        <Typography variant="body1" paragraph>
          You must be at least 18 years old to use GetTrainMate. You are responsible for
          maintaining the security of your account and for all activity that occurs under it. You
          must provide accurate and complete profile information.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          4. User Conduct
        </Typography>
        <Typography variant="body1" paragraph>
          You agree to use GetTrainMate lawfully and respectfully. Prohibited behavior includes
          harassment, impersonation, fraud, spam, and any content that is abusive, illegal, or
          violates others&apos; rights. We reserve the right to suspend or terminate accounts that
          violate these terms.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          5. Credits and Payments
        </Typography>
        <Typography variant="body1" paragraph>
          GetTrainMate is free to explore. New accounts receive 3 free credits. Additional credits
          are sold as one-time packs (currently Go, Best Value, Power, and Elite — see the Pricing
          page for current pack sizes and prices). Credit packs are one-time purchases: there is no
          subscription, no recurring payment, and nothing renews automatically. Purchased credits do
          not expire and remain in your account until used. Credits are spent on actions such as
          unlocking chats, AI icebreakers, profile boosts, AI match insights, revealing likes, and
          AI workout plans; the credit cost of each action is shown on the Pricing page and in the
          app before you spend.
        </Typography>
        <Typography variant="body1" paragraph>
          Payments are processed securely through Stripe. The app does not process refunds or
          payment adjustments directly; submit a request via the Contact form (choose &apos;Billing
          &amp; subscriptions&apos;) and we may handle approved changes manually in Stripe.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          6. Disclaimer
        </Typography>
        <Typography variant="body1" paragraph>
          GetTrainMate facilitates connections between users. We do not guarantee the accuracy,
          safety, or conduct of other users. You are responsible for your own safety when meeting
          other members in person. Exercise caution and meet in public places.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          7. Limitation of Liability
        </Typography>
        <Typography variant="body1" paragraph>
          To the extent permitted by law, GetTrainMate shall not be liable for any indirect,
          incidental, special, or consequential damages arising from your use of the service.
        </Typography>
      </Box>
      <Box component="section" sx={{ mt: 3 }}>
        <Typography variant="h6" gutterBottom>
          8. Changes
        </Typography>
        <Typography variant="body1" paragraph>
          We may update these terms from time to time. Continued use of the service after changes
          constitutes acceptance of the new terms.
        </Typography>
      </Box>
        <Box component="section" sx={{ mt: 3 }}>
          <Typography variant="h6" gutterBottom>
            9. Contact
          </Typography>
          <Typography variant="body1" paragraph>
            For questions about these terms, contact us at support@gettrainmate.com.
          </Typography>
        </Box>
      </Container>
    </PageShell>
  );
};
