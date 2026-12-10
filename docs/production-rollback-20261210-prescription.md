# Production rollback — prescription send, 10 December 2026

Taken before the deploy that lets a doctor send a saved medication by email or to one pharmacy store. The image below was the healthy task on ECS before `:latest` moved. Restoring it removes Send Prescription.

| | |
| --- | --- |
| Date | 2026-12-10 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/98ffac4d509641ff93f71bf951a18841` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261210-pre-prescription` |
| Image digest | `sha256:c47de47612465dcdfa5a917de9b9acd86c8617a95ed3b49377d46df8bd795c66` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `5c22d03` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261210-pre-prescription"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:c47de47612465dcdfa5a917de9b9acd86c8617a95ed3b49377d46df8bd795c66`.

The feature commit message is "Let a doctor send a saved medication as an email or electronic prescription." To return the git branch to the code that was in production before this deploy, check out `24b232d`. Leave the backup image in ECR either way. The older image `backup-20261206-pre-controls-stack` is unchanged.
