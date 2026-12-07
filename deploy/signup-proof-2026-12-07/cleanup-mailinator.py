import boto3

c = boto3.client("cognito-idp", region_name="us-east-1")
username = "cea186c4-dc05-4f61-a58e-72b4e55c3e8a"
c.admin_delete_user(UserPoolId="us-east-1_MRv5xL2l5", Username=username)
print(f"deleted {username}")
