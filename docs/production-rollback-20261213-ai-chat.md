# Production rollback — AI chatbot walkthrough, 13 December 2026

Taken before the deploy that lets any visitor walk through each feature with a human voice. The image below was the healthy task on ECS before `:latest` moved. Restoring it removes the AI Chat walkthrough and returns spoken help to the previous voice path.

| | |
| --- | --- |
| Date | 2026-12-13 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/4bfdb719b350434499a60f15badeaa8a` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261213-pre-ai-chat` |
| Image digest | `sha256:7f04e9487bbe703bdc98296812ddb627527ffb0bb935484285946ec57bff6fb5` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `be66804` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261213-pre-ai-chat"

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

Confirm the new running task is HEALTHY and its image digest is `sha256:7f04e9487bbe703bdc98296812ddb627527ffb0bb935484285946ec57bff6fb5`.

The feature commit message is "Let any visitor walk through each feature with a human voice that matches the guide." To return the git branch to the code that was in production before this deploy, check out `19a4121`. Leave the backup image in ECR either way. The older image `backup-20261210-pre-prescription` is unchanged.
