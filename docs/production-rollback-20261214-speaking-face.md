# Production rollback — speaking face, 14 December 2026

Taken before the deploy that lets the guide's mouth move like speech and rest when she stops talking. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the face that flashes through every photo while she speaks.

| | |
| --- | --- |
| Date | 2026-12-14 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/c0f25d6e8a3c4146986d39d658256d32` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261214-pre-speaking-face` |
| Image digest | `sha256:695632900aa4486fb03ef5b2deaf3dd87f409a34734096ad8d214d84cec8a8d8` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `7b8d856` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261214-pre-speaking-face"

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

Confirm the new running task is HEALTHY and its image digest is `sha256:695632900aa4486fb03ef5b2deaf3dd87f409a34734096ad8d214d84cec8a8d8`.

The feature commit message is "Let the guide's mouth move like speech and rest when she stops talking." To return the git branch to the code that was in production before this deploy, check out `ac49ccd`. Leave the backup image in ECR either way. The older image `backup-20261213-pre-calendar-notes` is unchanged.
